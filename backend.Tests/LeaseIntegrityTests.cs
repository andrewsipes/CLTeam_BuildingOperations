using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Modules.Occupancy;
using BuildingOperations.Modules.Properties;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task LeaseIntegrityRequiresAnExplicitTransaction()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => LeaseRules.RequireAvailableAsync(
            db, factory.UnitId, new DateOnly(2035, 1, 1), new DateOnly(2035, 2, 1), CancellationToken.None));
    }

    [Theory]
    [InlineData(IsolationLevel.ReadUncommitted)]
    [InlineData(IsolationLevel.Snapshot)]
    public async Task LeaseIntegrityRejectsIsolationThatCanHideConflicts(IsolationLevel isolation)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(isolation);
        await Assert.ThrowsAsync<InvalidOperationException>(() => LeaseRules.RequireAvailableAsync(
            db, factory.UnitId, new DateOnly(2035, 1, 1), new DateOnly(2035, 2, 1), CancellationToken.None));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LeaseIntegritySerializesAnEmptyUnitAndRechecksAfterCommitOrRollback(bool commitFirst)
    {
        var unit = await IntegrityUnitAsync();
        await using var firstScope = factory.Services.CreateAsyncScope();
        await using var secondScope = factory.Services.CreateAsyncScope();
        await using var observerScope = factory.Services.CreateAsyncScope();
        var first = firstScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var second = secondScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var observer = observerScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        var from = new DateOnly(2035, 1, 1);
        var until = from.AddMonths(1);
        await using var firstTx = await first.Database.BeginTransactionAsync(ct);
        await LeaseRules.RequireAvailableAsync(first, unit.Id, from, until, ct);
        var holder = await first.Database.SqlQuery<short>($"SELECT @@SPID AS [Value]").SingleAsync(ct);
        var primaryKeyLocks = await observer.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS [Value]
            FROM sys.dm_tran_locks AS l
            JOIN sys.partitions AS p ON p.hobt_id = l.resource_associated_entity_id
            JOIN sys.indexes AS i ON i.object_id = p.object_id AND i.index_id = p.index_id
            WHERE l.resource_database_id = DB_ID() AND l.request_session_id = {holder}
              AND i.object_id = OBJECT_ID(N'Units') AND i.is_primary_key = 1
              AND l.resource_type = N'KEY' AND l.request_status = N'GRANT'
              AND l.request_mode IN (N'U', N'X', N'RangeS-U')
            """).SingleAsync(ct);
        Assert.True(primaryKeyLocks > 0, "The unit guard must hold the shared primary-key index lock.");
        await using var secondTx = await second.Database.BeginTransactionAsync(ct);
        var waiter = await second.Database.SqlQuery<short>($"SELECT @@SPID AS [Value]").SingleAsync(ct);
        var secondAttempt = Record.ExceptionAsync(async () =>
        {
            await LeaseRules.RequireAvailableAsync(second, unit.Id, from, until, ct);
            second.Leases.Add(new Lease { UnitId = unit.Id, HouseholdId = factory.HouseholdId, From = from, Until = until });
            await second.SaveChangesAsync(ct);
            await secondTx.CommitAsync(ct);
        });
        var blocked = false;
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < deadline)
            {
                blocked = await observer.Database.SqlQuery<int>($"""
                    SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests
                    WHERE session_id = {waiter} AND blocking_session_id = {holder}
                    """).SingleAsync(ct) == 1;
                if (blocked) break;
                await Task.Delay(25, ct);
            }
            // Prove the parent lock blocks the waiter before any lease row exists.
            first.Leases.Add(new Lease { UnitId = unit.Id, HouseholdId = factory.HouseholdId, From = from, Until = until });
            await first.SaveChangesAsync(ct);
        }
        finally
        {
            if (commitFirst) await firstTx.CommitAsync(ct);
            else await firstTx.RollbackAsync(ct);
        }
        var failure = await secondAttempt;
        if (failure is not null) await secondTx.RollbackAsync(ct);
        Assert.True(blocked, "The second SQL session must demonstrably wait on the first unit-row lock.");
        if (commitFirst)
            Assert.Equal("lease_overlap", Assert.IsType<DomainException>(failure).Code);
        else
            Assert.Null(failure);
        Assert.Equal(1, await observer.Leases.CountAsync(l => l.UnitId == unit.Id, ct));
    }

    [Fact]
    public async Task LeaseIntegrityDoesNotSerializeDifferentUnits()
    {
        var firstUnit = await IntegrityUnitAsync();
        var secondUnit = await IntegrityUnitAsync();
        await using var firstScope = factory.Services.CreateAsyncScope();
        await using var secondScope = factory.Services.CreateAsyncScope();
        var first = firstScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var second = secondScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        var from = new DateOnly(2035, 1, 1);
        var until = from.AddDays(1);
        await using var firstTx = await first.Database.BeginTransactionAsync(ct);
        await LeaseRules.RequireAvailableAsync(first, firstUnit.Id, from, until, ct);
        await using var secondTx = await second.Database.BeginTransactionAsync(ct);
        await LeaseRules.RequireAvailableAsync(second, secondUnit.Id, from, until, ct);
        second.Leases.Add(new Lease { UnitId = secondUnit.Id, HouseholdId = factory.HouseholdId, From = from, Until = until });
        await second.SaveChangesAsync(ct);
        await secondTx.CommitAsync(ct);
        await firstTx.RollbackAsync(ct);
    }

    [Theory]
    [InlineData(0, 10, false, false)]
    [InlineData(-5, 5, false, false)]
    [InlineData(5, 15, false, false)]
    [InlineData(2, 8, false, false)]
    [InlineData(-5, 15, false, false)]
    [InlineData(0, 5, false, false)]
    [InlineData(5, 10, false, false)]
    [InlineData(-10, 0, false, true)]
    [InlineData(10, 20, false, true)]
    [InlineData(0, 10, true, true)]
    [InlineData(3, 3, true, false)]
    [InlineData(8, 2, true, false)]
    public async Task LeaseIntegrityUsesHalfOpenIntervalsAndIgnoresOnlyCancelledConflicts(
        int start, int end, bool cancelled, bool accepted)
    {
        var unit = await IntegrityUnitAsync();
        var from = new DateOnly(2035, 1, 1);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            db.Leases.Add(new Lease
            {
                UnitId = unit.Id,
                HouseholdId = factory.HouseholdId,
                From = from,
                Until = from.AddDays(10),
                Cancelled = cancelled
            });
            await db.SaveChangesAsync();
        }
        using var client = factory.Client(ApiFactory.ManagerOid);
        using var response = await client.PostAsJsonAsync($"/api/v1/units/{unit.Id}/leases",
            new { householdId = factory.HouseholdId, from = from.AddDays(start), until = from.AddDays(end), monthlyRent = 0 });
        if (accepted)
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        else
        {
            var invalidDates = end <= start;
            var problem = await ReadProblemAsync(response,
                invalidDates ? HttpStatusCode.UnprocessableEntity : HttpStatusCode.Conflict);
            Assert.Equal(invalidDates ? "invalid_lease" : "lease_overlap", problem.GetProperty("title").GetString());
        }
    }

    [Theory]
    [InlineData(1, 1, 1, 1, 1, 2)]
    [InlineData(9999, 12, 30, 9999, 12, 31)]
    public async Task LeaseIntegrityPreservesSqlDateExtremesAndZeroRent(
        int fromYear, int fromMonth, int fromDay, int untilYear, int untilMonth, int untilDay)
    {
        var unit = await IntegrityUnitAsync();
        var from = new DateOnly(fromYear, fromMonth, fromDay);
        var until = new DateOnly(untilYear, untilMonth, untilDay);
        using var client = factory.Client(ApiFactory.ManagerOid);
        using var response = await client.PostAsJsonAsync($"/api/v1/units/{unit.Id}/leases",
            new { householdId = factory.HouseholdId, from, until, monthlyRent = 0 });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var lease = await scope.ServiceProvider.GetRequiredService<OperationsDbContext>()
            .Leases.SingleAsync(l => l.UnitId == unit.Id);
        Assert.Equal(from, lease.From);
        Assert.Equal(until, lease.Until);
        Assert.Equal(0, lease.MonthlyRent);
    }

    [Theory]
    [InlineData("create", "move-in")]
    [InlineData("move-in", "move-in")]
    [InlineData("create", "amend")]
    [InlineData("amend", "amend")]
    [InlineData("create", "reactivate")]
    [InlineData("reactivate", "reactivate")]
    [InlineData("activate", "activate")]
    [InlineData("create", "activate")]
    public async Task LeaseIntegrityAllApiWritersShareTheSameBoundary(string firstWriter, string secondWriter)
    {
        var unit = await IntegrityUnitAsync();
        var from = new DateOnly(2035, 1, 1);
        var until = from.AddDays(10);
        using var client = factory.Client(ApiFactory.ManagerOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var peopleBefore = await db.People.CountAsync();
        var householdsBefore = await db.Households.CountAsync();
        var membersBefore = await db.Members.CountAsync();
        var occupantsBefore = await db.Occupancies.CountAsync();
        var first = await PrepareWriter(firstWriter, 1);
        var second = await PrepareWriter(secondWriter, 2);
        var results = await Task.WhenAll(first(), second());
        try
        {
            Assert.Single(results, r => r.IsSuccessStatusCode);
            var conflict = Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal("lease_overlap",
                (await ReadProblemAsync(conflict, HttpStatusCode.Conflict)).GetProperty("title").GetString());
            Assert.Equal(1, await db.Leases.CountAsync(l => l.UnitId == unit.Id && !l.Cancelled && l.From < until && l.Until > from));
            var writers = new[] { firstWriter, secondWriter };
            var inactiveDraftCount = results.Zip(writers).Count(pair =>
                pair.Second == "activate" && pair.First.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal(inactiveDraftCount, await db.LeaseDrafts.CountAsync(d => d.UnitId == unit.Id));
            var moveInWinner = results.Select((r, i) => (Response: r, Writer: i == 0 ? firstWriter : secondWriter))
                .Count(x => x.Response.IsSuccessStatusCode && x.Writer == "move-in");
            Assert.Equal(peopleBefore + moveInWinner, await db.People.CountAsync());
            Assert.Equal(householdsBefore + moveInWinner, await db.Households.CountAsync());
            Assert.Equal(membersBefore + moveInWinner, await db.Members.CountAsync());
            Assert.Equal(occupantsBefore + moveInWinner, await db.Occupancies.CountAsync());
        }
        finally
        {
            foreach (var response in results) response.Dispose();
        }

        async Task<Func<Task<HttpResponseMessage>>> PrepareWriter(string writer, int ordinal)
        {
            if (writer == "create")
                return () => client.PostAsJsonAsync($"/api/v1/units/{unit.Id}/leases",
                    new { householdId = factory.HouseholdId, from, until, monthlyRent = 0 });
            if (writer == "move-in")
                return () => client.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/residents",
                    new
                    {
                        unitId = unit.Id,
                        displayName = "Integrity resident",
                        householdName = "Integrity household",
                        email = "integrity@example.invalid",
                        phone = SyntheticContacts.Phone,
                        from,
                        until,
                        monthlyRent = 0
                    });
            if (writer == "activate")
            {
                var draft = await CreateLeaseDraftAsync(client, unit.Id, from, until);
                return () => client.PostAsync($"{LeaseDraftsPath}/{draft.Id}/activate", null);
            }
            var lease = new Lease
            {
                UnitId = unit.Id,
                HouseholdId = factory.HouseholdId,
                From = from.AddDays(ordinal * 30),
                Until = until.AddDays(ordinal * 30),
                Cancelled = writer == "reactivate"
            };
            db.Leases.Add(lease);
            await db.SaveChangesAsync();
            return () => client.PutAsJsonAsync($"/api/v1/leases/{lease.Id}",
                new { from, until, monthlyRent = 0, cancelled = false, version = Convert.ToBase64String(lease.Version) });
        }
    }

    [Fact]
    public async Task LeaseDraftDoesNotGrantResidentAccessUntilActivation()
    {
        var unit = await IntegrityUnitAsync();
        var from = DateOnly.FromDateTime(DateTime.UtcNow);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var draft = await CreateLeaseDraftAsync(manager, unit.Id, from, from.AddDays(5));
        using var draftResponse = await manager.GetAsync($"{LeaseDraftsPath}/{draft.Id}");
        Assert.Equal(HttpStatusCode.OK, draftResponse.StatusCode);
        var listed = await manager.GetFromJsonAsync<Page<LeaseDraftResponse>>(LeaseDraftsPath);
        Assert.Contains(listed!.Items, item => item.Id == draft.Id);
        var leasePath = $"/api/v1/units/{unit.Id}/leases";
        var leasesBefore = await resident.GetFromJsonAsync<Page<Lease>>(leasePath);
        Assert.Empty(leasesBefore!.Items);
        var before = await manager.GetFromJsonAsync<JsonElement>(
            $"/api/v1/buildings/{factory.BuildingId}/map");
        Assert.DoesNotContain(before.GetProperty("occupiedUnitIds").EnumerateArray(), id => id.GetGuid() == unit.Id);

        using var activation = await manager.PostAsync($"{LeaseDraftsPath}/{draft.Id}/activate", null);
        Assert.Equal(HttpStatusCode.Created, activation.StatusCode);
        Assert.Equal($"/api/v1/leases/{draft.Id}", activation.Headers.Location?.OriginalString);
        var leasesAfter = await resident.GetFromJsonAsync<Page<Lease>>(leasePath);
        Assert.Equal(draft.Id, Assert.Single(leasesAfter!.Items).Id);
        var after = await manager.GetFromJsonAsync<JsonElement>(
            $"/api/v1/buildings/{factory.BuildingId}/map");
        Assert.DoesNotContain(after.GetProperty("occupiedUnitIds").EnumerateArray(), id => id.GetGuid() == unit.Id);
        using var occupancy = await manager.PostAsJsonAsync($"/api/v1/leases/{draft.Id}/occupancy", new { from });
        occupancy.EnsureSuccessStatusCode();
        var afterMoveIn = await manager.GetFromJsonAsync<JsonElement>(
            $"/api/v1/buildings/{factory.BuildingId}/map");
        Assert.Contains(afterMoveIn.GetProperty("occupiedUnitIds").EnumerateArray(), id => id.GetGuid() == unit.Id);
        using var repeat = await manager.PostAsync($"{LeaseDraftsPath}/{draft.Id}/activate", null);
        Assert.Equal(HttpStatusCode.NotFound, repeat.StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.False(await db.LeaseDrafts.AnyAsync(d => d.Id == draft.Id));
        var lease = await db.Leases.SingleAsync(l => l.Id == draft.Id);
        Assert.Equal((unit.Id, factory.HouseholdId, draft.From, draft.Until, 825m),
            (lease.UnitId, lease.HouseholdId, lease.From, lease.Until, lease.MonthlyRent));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.BuildingId == factory.BuildingId && a.ResourceId == draft.Id &&
            a.Action == "lease.activated" && a.ActorType == "Account" && a.Outcome == "Success"));
    }

    [Fact]
    public async Task LeaseDraftsAreScopedToTheManagingBuilding()
    {
        var unit = await IntegrityUnitAsync();
        var from = new DateOnly(2035, 1, 1);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var draft = await CreateLeaseDraftAsync(manager, unit.Id, from, from.AddDays(5));
        var item = $"{LeaseDraftsPath}/{draft.Id}";
        foreach (var oid in new[] { ApiFactory.OutsiderOid, ApiFactory.ResidentOid, ApiFactory.TechnicianOid })
        {
            using var client = factory.Client(oid);
            using var list = await client.GetAsync(LeaseDraftsPath);
            using var detail = await client.GetAsync(item);
            using var creation = await client.PostAsJsonAsync(LeaseDraftsPath,
                new LeaseDraftRequest(unit.Id, factory.HouseholdId, draft.From, draft.Until, 825));
            using var activation = await client.PostAsync($"{item}/activate", null);
            Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, detail.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, creation.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, activation.StatusCode);
        }
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        using var crossBuilding = await outsider.PostAsync(
            $"/api/v1/buildings/{factory.OtherBuildingId}/lease-drafts/{draft.Id}/activate", null);
        Assert.Equal(HttpStatusCode.NotFound, crossBuilding.StatusCode);
    }

    [Fact]
    public async Task LeaseDraftRentMatchesStorageAndCreationAudit()
    {
        var unit = await IntegrityUnitAsync();
        var from = new DateOnly(2035, 1, 1);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var response = await manager.PostAsJsonAsync(LeaseDraftsPath,
            new LeaseDraftRequest(unit.Id, factory.HouseholdId, from, from.AddDays(5), 825.12345m));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var draft = Assert.IsType<LeaseDraftResponse>(await response.Content.ReadFromJsonAsync<LeaseDraftResponse>());
        Assert.Equal(825.1235m, draft.MonthlyRent);
        var persisted = await manager.GetFromJsonAsync<LeaseDraftResponse>(response.Headers.Location);
        Assert.Equal(draft, persisted);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var audit = await db.Audit.SingleAsync(a => a.ResourceId == draft.Id && a.Action == "lease.draft_created");
        using var json = JsonDocument.Parse(audit.ChangesJson);
        var change = Assert.Single(json.RootElement.GetProperty("changes").EnumerateArray());
        Assert.Equal(draft.MonthlyRent, change.GetProperty("after").GetProperty("MonthlyRent").GetDecimal());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LeaseDraftAndClassificationWaitOnTheSameUnitLock(bool activationCommitsFirst)
    {
        var unit = await IntegrityUnitAsync();
        var from = new DateOnly(2035, 1, 1);
        var until = from.AddDays(5);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var draft = activationCommitsFirst ? await CreateLeaseDraftAsync(manager, unit.Id, from, until) : null;
        await using var holderScope = factory.Services.CreateAsyncScope();
        await using var observerScope = factory.Services.CreateAsyncScope();
        var holderDb = holderScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var observer = observerScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = timeout.Token;
        await using var tx = await holderDb.Database.BeginTransactionAsync(ct);
        await LeaseRules.LockUnitAsync(holderDb, unit.Id, ct);
        var holder = await holderDb.Database.SqlQuery<short>($"SELECT @@SPID AS [Value]").SingleAsync(ct);

        var waiter = activationCommitsFirst
            ? manager.PutAsJsonAsync($"/api/v1/buildings/{unit.BuildingId}/units/{unit.Id}",
                new UnitRequest(unit.FloorId, unit.Number, unit.Area, unit.X, unit.Y, unit.Width, unit.Height, true), ct)
            : manager.PostAsJsonAsync(LeaseDraftsPath,
                new LeaseDraftRequest(unit.Id, factory.HouseholdId, from, until, 825m), ct);
        try
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(TimeSpan.FromSeconds(10));
            while (!waiter.IsCompleted && !wait.IsCancellationRequested)
            {
                var blocked = await observer.Database.SqlQuery<int>($"""
                    SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests AS r
                    CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) AS s
                    WHERE r.blocking_session_id = {holder}
                      AND s.text LIKE N'%UPDLOCK, HOLDLOCK, INDEX(%PK_Units%'
                    """).SingleAsync(ct);
                if (blocked == 1) break;
                await Task.Delay(25, ct);
            }
            Assert.False(wait.IsCancellationRequested || waiter.IsCompleted,
                "The API request must wait on the shared unit guard before writing or rejecting.");
            if (draft is not null)
            {
                holderDb.Leases.Add(new Lease
                {
                    Id = draft.Id,
                    UnitId = unit.Id,
                    HouseholdId = draft.HouseholdId,
                    From = from,
                    Until = until,
                    MonthlyRent = draft.MonthlyRent
                });
                holderDb.LeaseDrafts.Remove(await holderDb.LeaseDrafts.SingleAsync(d => d.Id == draft.Id, ct));
            }
            else
                (await holderDb.Units.SingleAsync(u => u.Id == unit.Id, ct)).IsCommonSpace = true;
            await holderDb.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        finally
        {
            await tx.DisposeAsync();
        }

        using var response = await waiter;
        var problem = await ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal(activationCommitsFirst ? "unit_in_use" : "invalid_lease", problem.GetProperty("title").GetString());
        Assert.Equal(!activationCommitsFirst, await observer.Units.Where(u => u.Id == unit.Id).Select(u => u.IsCommonSpace).SingleAsync(ct));
        Assert.Equal(activationCommitsFirst, await observer.Leases.AnyAsync(l => l.UnitId == unit.Id, ct));
        Assert.False(await observer.LeaseDrafts.AnyAsync(d => d.UnitId == unit.Id, ct));
    }

    [Fact]
    public async Task LeaseTermsCarryThroughActivationWithoutPublishingNotesOrCreatingFinancialRecords()
    {
        var unit = await IntegrityUnitAsync();
        var from = DateOnly.FromDateTime(DateTime.UtcNow);
        const string notes = "Synthetic key handover note";
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var admin = factory.Client(ApiFactory.AdminOid);
        var request = new LeaseDraftRequest(unit.Id, factory.HouseholdId, from, from.AddDays(5), 825,
            new LeaseTermsRequest("eur", 250.12555m, $" {notes} "));
        using var created = await manager.PostAsJsonAsync(LeaseDraftsPath, request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = Assert.IsType<LeaseDraftResponse>(await created.Content.ReadFromJsonAsync<LeaseDraftResponse>());
        Assert.Equal(("EUR", 250.1256m, notes), (draft.Currency!, draft.Deposit!.Value, draft.Notes!));
        Assert.Equal(draft, await manager.GetFromJsonAsync<LeaseDraftResponse>(created.Headers.Location));
        using var denied = await resident.GetAsync(created.Headers.Location);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var charges = await db.StatementLines.CountAsync();
        var payments = await db.Payments.CountAsync();

        using var activation = await manager.PostAsync($"{LeaseDraftsPath}/{draft.Id}/activate", null);
        Assert.Equal(HttpStatusCode.Created, activation.StatusCode);
        var active = await activation.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("EUR", active.GetProperty("currency").GetString());
        Assert.Equal(250.1256m, active.GetProperty("deposit").GetDecimal());
        Assert.False(active.TryGetProperty("notes", out _));
        var buildingPath = $"/api/v1/buildings/{factory.BuildingId}/leases";
        var list = await manager.GetFromJsonAsync<Page<BuildingLeaseTermsResponse>>(buildingPath);
        Assert.Equal(notes, Assert.Single(list!.Items, l => l.Id == draft.Id).Notes);
        var adminList = await admin.GetFromJsonAsync<Page<BuildingLeaseTermsResponse>>(buildingPath);
        Assert.Null(Assert.Single(adminList!.Items, l => l.Id == draft.Id).Notes);
        var history = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/units/{unit.Id}/leases");
        var item = Assert.Single(history.GetProperty("items").EnumerateArray());
        Assert.Equal("EUR", item.GetProperty("currency").GetString());
        Assert.Equal(250.1256m, item.GetProperty("deposit").GetDecimal());
        Assert.False(item.TryGetProperty("notes", out _));
        var audits = await db.Audit.Where(a => a.ResourceId == draft.Id &&
            (a.Action == "lease.draft_created" || a.Action == "lease.activated")).ToListAsync();
        Assert.Equal(2, audits.Count);
        Assert.All(audits, a =>
        {
            Assert.Contains("[redacted]", a.ChangesJson);
            Assert.DoesNotContain(notes, a.ChangesJson);
        });
        Assert.Equal(charges, await db.StatementLines.CountAsync());
        Assert.Equal(payments, await db.Payments.CountAsync());
    }

    [Fact]
    public async Task LeaseTermsRejectMalformedFieldsAndKeepOmittedLegacyTermsUnknown()
    {
        var unit = await IntegrityUnitAsync();
        var from = new DateOnly(2035, 1, 1);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        foreach (var terms in new[] { new LeaseTermsRequest("12X"), new LeaseTermsRequest("EUR", -1),
                     new LeaseTermsRequest("EUR", notes: new string('x', 1001)) })
        {
            using var invalid = await manager.PostAsJsonAsync(LeaseDraftsPath,
                new LeaseDraftRequest(unit.Id, factory.HouseholdId, from, from.AddDays(5), 825, terms));
            await ReadProblemAsync(invalid, HttpStatusCode.BadRequest);
        }
        var legacy = await CreateLeaseDraftAsync(manager, unit.Id, from, from.AddDays(5));
        Assert.Null(legacy.Currency);
        Assert.Null(legacy.Deposit);
        Assert.Null(legacy.Notes);
        using var direct = await manager.PostAsJsonAsync($"/api/v1/units/{unit.Id}/leases",
            new LeaseRequest(factory.HouseholdId, from, from.AddDays(5), 825, new LeaseTermsRequest("EUR", 0)));
        Assert.Equal(HttpStatusCode.Created, direct.StatusCode);
        var lease = await direct.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0m, lease.GetProperty("deposit").GetDecimal());
        Assert.Equal("EUR", lease.GetProperty("currency").GetString());
    }

    [Fact]
    public async Task LeaseDraftCancellationRetainsHistoryAndPreventsActivation()
    {
        var unit = await IntegrityUnitAsync();
        var from = new DateOnly(2035, 1, 1);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        var draft = await CreateLeaseDraftAsync(manager, unit.Id, from, from.AddDays(5));
        var path = $"{LeaseDraftsPath}/{draft.Id}";
        using var denied = await outsider.PostAsync($"{path}/cancel", null);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var cancelled = await manager.PostAsync($"{path}/cancel", null);
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);

        var saved = await manager.GetFromJsonAsync<LeaseDraftResponse>(path);
        var cancelledAt = Assert.IsType<DateTimeOffset>(saved?.CancelledAt);
        Assert.Equal(TimeSpan.Zero, cancelledAt.Offset);
        using var activation = await manager.PostAsync($"{path}/activate", null);
        Assert.Equal("lease_draft_cancelled",
            (await ReadProblemAsync(activation, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        using var retry = await manager.PostAsync($"{path}/cancel", null);
        Assert.Equal("lease_draft_cancelled",
            (await ReadProblemAsync(retry, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        using var reclassification = await manager.PutAsJsonAsync($"/api/v1/buildings/{unit.BuildingId}/units/{unit.Id}",
            new UnitRequest(unit.FloorId, unit.Number, unit.Area, unit.X, unit.Y, unit.Width, unit.Height, true));
        Assert.Equal("unit_in_use", (await ReadProblemAsync(reclassification, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        using var deleteRequest = new HttpRequestMessage(HttpMethod.Delete,
            $"/api/v1/buildings/{factory.BuildingId}/units/{unit.Id}")
        {
            Content = JsonContent.Create(new { unit.Version })
        };
        using var delete = await manager.SendAsync(deleteRequest);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.NotNull((await db.Units.SingleAsync(u => u.Id == unit.Id)).DeletedAt);
        Assert.Equal(cancelledAt, (await db.LeaseDrafts.SingleAsync(d => d.Id == draft.Id)).CancelledAt);
        Assert.False(await db.Leases.AnyAsync(l => l.Id == draft.Id));
        var audit = await db.Audit.SingleAsync(a => a.ResourceId == draft.Id &&
            a.Action == "lease.draft_cancelled" && a.Outcome == "Success");
        using var json = JsonDocument.Parse(audit.ChangesJson);
        var change = Assert.Single(json.RootElement.GetProperty("changes").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, change.GetProperty("before").GetProperty("CancelledAt").ValueKind);
        Assert.Equal(cancelledAt, change.GetProperty("after").GetProperty("CancelledAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task LeaseDraftActivationAndCancellationAreMutuallyExclusive()
    {
        var unit = await IntegrityUnitAsync();
        var from = new DateOnly(2035, 1, 1);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var draft = await CreateLeaseDraftAsync(manager, unit.Id, from, from.AddDays(5));
        var path = $"{LeaseDraftsPath}/{draft.Id}";
        var activate = manager.PostAsync($"{path}/activate", null);
        var cancel = manager.PostAsync($"{path}/cancel", null);
        await Task.WhenAll(activate, cancel);
        using var activated = await activate;
        using var cancelled = await cancel;
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var hasLease = await db.Leases.AnyAsync(l => l.Id == draft.Id);
        var storedDraft = await db.LeaseDrafts.SingleOrDefaultAsync(d => d.Id == draft.Id);
        if (activated.StatusCode == HttpStatusCode.Created)
        {
            Assert.Equal(HttpStatusCode.NotFound, cancelled.StatusCode);
            Assert.True(hasLease);
            Assert.Null(storedDraft);
        }
        else
        {
            Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
            Assert.Equal("lease_draft_cancelled",
                (await ReadProblemAsync(activated, HttpStatusCode.Conflict)).GetProperty("title").GetString());
            Assert.False(hasLease);
            Assert.NotNull(storedDraft?.CancelledAt);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public async Task LinkedRenewalPreservesThePreviousLeaseAndStillRequiresActivation(int gap)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var previous = await db.Leases.AsNoTracking().SingleAsync(l => l.UnitId == factory.UnitId);
        var from = previous.Until.AddDays(gap);
        const string notes = "Synthetic renewal handover";
        var request = new LeaseRenewalRequest(from, from.AddMonths(3), 1234.56789m,
            new LeaseTermsRequest("eur", 250.12555m, notes));
        var renewal = $"/api/v1/buildings/{factory.BuildingId}/leases/{previous.Id}/renewal-drafts";
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var wrongManager = factory.Client(ApiFactory.OutsiderOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var denied = await resident.PostAsJsonAsync(renewal, request);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var crossBuilding = await wrongManager.PostAsJsonAsync(
            $"/api/v1/buildings/{factory.OtherBuildingId}/leases/{previous.Id}/renewal-drafts", request);
        Assert.Equal(HttpStatusCode.NotFound, crossBuilding.StatusCode);
        using var invalid = await manager.PostAsJsonAsync(renewal, request with { From = previous.Until.AddDays(-1) });
        Assert.Equal("invalid_renewal_start",
            (await ReadProblemAsync(invalid, HttpStatusCode.UnprocessableEntity)).GetProperty("title").GetString());

        using var created = await manager.PostAsJsonAsync(renewal, request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = Assert.IsType<LeaseDraftResponse>(await created.Content.ReadFromJsonAsync<LeaseDraftResponse>());
        Assert.Equal((previous.Id, previous.UnitId, previous.HouseholdId, from, request.Until, 1234.5679m),
            (draft.PreviousLeaseId!.Value, draft.UnitId, draft.HouseholdId, draft.From, draft.Until, draft.MonthlyRent));
        Assert.Equal(draft, await manager.GetFromJsonAsync<LeaseDraftResponse>(created.Headers.Location));
        Assert.Equal(("EUR", 250.1256m, notes), (draft.Currency!, draft.Deposit!.Value, draft.Notes!));
        Assert.False(await db.Leases.AnyAsync(l => l.Id == draft.Id));
        Assert.Equal(previous.Version, (await db.Leases.AsNoTracking().SingleAsync(l => l.Id == previous.Id)).Version);

        using var activated = await manager.PostAsync($"{LeaseDraftsPath}/{draft.Id}/activate", null);
        Assert.Equal(HttpStatusCode.Created, activated.StatusCode);
        var active = await db.Leases.AsNoTracking().SingleAsync(l => l.Id == draft.Id);
        Assert.Equal(previous.Id, active.PreviousLeaseId);
        Assert.Equal(("EUR", 250.1256m, notes), (active.Currency!, active.Deposit!.Value, active.Notes!));
        Assert.False(await db.LeaseDrafts.AnyAsync(d => d.Id == draft.Id));
        var unchanged = await db.Leases.AsNoTracking().SingleAsync(l => l.Id == previous.Id);
        Assert.Equal(previous.Version, unchanged.Version);
        Assert.Equal(previous.Until, unchanged.Until);
        Assert.Equal(previous.MonthlyRent, unchanged.MonthlyRent);
        Assert.Equal((previous.Currency, previous.Deposit, previous.Notes), (unchanged.Currency, unchanged.Deposit, unchanged.Notes));
        var audit = await db.Audit.SingleAsync(a => a.ResourceId == draft.Id && a.Action == "lease.renewal_drafted");
        using var auditJson = JsonDocument.Parse(audit.ChangesJson);
        var change = Assert.Single(auditJson.RootElement.GetProperty("changes").EnumerateArray());
        Assert.Equal(previous.Id, change.GetProperty("after").GetProperty("PreviousLeaseId").GetGuid());
        Assert.DoesNotContain(notes, audit.ChangesJson);
    }

    [Fact]
    public async Task CancelledLeaseCannotBeUsedAsRenewalSource()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var lease = await db.Leases.AsNoTracking().SingleAsync(l => l.UnitId == factory.UnitId);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var renewalPath = $"/api/v1/buildings/{factory.BuildingId}/leases/{lease.Id}/renewal-drafts";
        var request = new LeaseRenewalRequest(lease.Until, lease.Until.AddMonths(1), lease.MonthlyRent);
        using var invalidRent = await manager.PostAsJsonAsync(renewalPath, request with { MonthlyRent = 100000001m });
        await ReadProblemAsync(invalidRent, HttpStatusCode.BadRequest);
        using var cancelled = await manager.PutAsJsonAsync($"/api/v1/leases/{lease.Id}",
            new { lease.From, lease.Until, lease.MonthlyRent, cancelled = true, lease.Version });
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);

        using var renewal = await manager.PostAsJsonAsync(renewalPath, request);
        Assert.Equal("renewal_source_cancelled",
            (await ReadProblemAsync(renewal, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        Assert.False(await db.LeaseDrafts.AnyAsync(d => d.PreviousLeaseId == lease.Id));
    }

    [Theory]
    [InlineData(true, "renewal_source_changed")]
    [InlineData(false, "lease_overlap")]
    public async Task RenewalActivationRechecksTheSourceAndOtherReservations(bool changeSource, string code)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var previous = await db.Leases.AsNoTracking().SingleAsync(l => l.UnitId == factory.UnitId);
        var from = previous.Until;
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var created = await manager.PostAsJsonAsync(
            $"/api/v1/buildings/{factory.BuildingId}/leases/{previous.Id}/renewal-drafts",
            new LeaseRenewalRequest(from, from.AddMonths(2), 900));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = Assert.IsType<LeaseDraftResponse>(await created.Content.ReadFromJsonAsync<LeaseDraftResponse>());
        if (changeSource)
        {
            using var amendment = await manager.PutAsJsonAsync($"/api/v1/leases/{previous.Id}", new
            {
                previous.From,
                until = from.AddDays(1),
                previous.MonthlyRent,
                previous.Cancelled,
                previous.Version
            });
            Assert.Equal(HttpStatusCode.OK, amendment.StatusCode);
        }
        else
        {
            using var competing = await manager.PostAsJsonAsync($"/api/v1/units/{previous.UnitId}/leases",
                new { previous.HouseholdId, from, until = from.AddMonths(1), monthlyRent = 900 });
            Assert.Equal(HttpStatusCode.Created, competing.StatusCode);
        }
        using var activation = await manager.PostAsync($"{LeaseDraftsPath}/{draft.Id}/activate", null);
        Assert.Equal(code, (await ReadProblemAsync(activation, HttpStatusCode.Conflict)).GetProperty("title").GetString());
        Assert.True(await db.LeaseDrafts.AnyAsync(d => d.Id == draft.Id && d.PreviousLeaseId == previous.Id));
        Assert.False(await db.Leases.AnyAsync(l => l.Id == draft.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RenewalContinuesMoveInMembershipOnlyWhenRequested(bool continueMemberships)
    {
        var unit = await IntegrityUnitAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var until = today.AddMonths(3);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var movedIn = await LifecycleBody(await manager.PostAsJsonAsync($"/api/v1/buildings/{factory.BuildingId}/residents",
            new
            {
                unitId = unit.Id,
                displayName = "Synthetic renewing resident",
                householdName = "Synthetic renewing household",
                email = "renewing@example.invalid",
                phone = SyntheticContacts.Phone,
                from = today.AddMonths(-2),
                until = today,
                monthlyRent = 825
            }));
        var personId = movedIn.GetProperty("personId").GetGuid();
        var householdId = movedIn.GetProperty("householdId").GetGuid();
        var leaseId = movedIn.GetProperty("leaseId").GetGuid();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var account = new UserAccount { ObjectId = Guid.NewGuid(), PersonId = personId };
        db.Accounts.Add(account);
        db.Roles.Add(new RoleAssignment { UserAccountId = account.Id, BuildingId = factory.BuildingId, Role = Role.Resident });
        await db.SaveChangesAsync();
        var originalMembership = await db.Members.AsNoTracking().SingleAsync(m => m.HouseholdId == householdId);
        Assert.Equal(today, originalMembership.Until);

        var renewalPath = $"/api/v1/buildings/{factory.BuildingId}/leases/{leaseId}/renewal-drafts";
        using var created = continueMemberships
            ? await manager.PostAsJsonAsync(renewalPath, new LeaseRenewalRequest(today, until, 825) { ContinueMemberships = true })
            : await manager.PostAsJsonAsync(renewalPath, new { from = today, until, monthlyRent = 825 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = Assert.IsType<LeaseDraftResponse>(await created.Content.ReadFromJsonAsync<LeaseDraftResponse>());
        Assert.Equal(continueMemberships, draft.ContinueMemberships);
        Assert.Equal(1, await db.Members.CountAsync(m => m.HouseholdId == householdId));
        using var activated = await manager.PostAsync($"{LeaseDraftsPath}/{draft.Id}/activate", null);
        Assert.Equal(HttpStatusCode.Created, activated.StatusCode);

        var periods = await db.Members.AsNoTracking().Where(m => m.HouseholdId == householdId).OrderBy(m => m.From).ToListAsync();
        Assert.Equal(continueMemberships ? 2 : 1, periods.Count);
        Assert.Equal(originalMembership.Version, periods[0].Version);
        if (continueMemberships)
            Assert.Equal((personId, today, (DateOnly?)until), (periods[1].PersonId, periods[1].From, periods[1].Until));
        using var resident = factory.Client(account.ObjectId);
        var history = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/units/{unit.Id}/leases");
        Assert.Equal(continueMemberships, history.GetProperty("items").EnumerateArray()
            .Any(item => item.GetProperty("id").GetGuid() == draft.Id));
        var choices = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/buildings/{factory.BuildingId}/maintenance-units");
        Assert.Equal(continueMemberships, choices.GetProperty("items").EnumerateArray()
            .Any(item => item.GetProperty("id").GetGuid() == unit.Id));
    }

    [Fact]
    public async Task RenewalContinuesOnlyEligibleMembershipsWithoutChangingHistory()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var lease = await db.Leases.AsNoTracking().SingleAsync(l => l.UnitId == factory.UnitId);
        var people = new[] { "eligible", "deleted", "departed", "overlapping" }
            .Select(name => new Person { DisplayName = name, Email = $"{name}@example.invalid", Phone = SyntheticContacts.Phone })
            .ToArray();
        people[1].DeletedAt = DateTimeOffset.UtcNow;
        var periods = people.Select((person, i) => new HouseholdMember
        {
            PersonId = person.Id,
            HouseholdId = lease.HouseholdId,
            From = lease.From,
            Until = i == 2 ? lease.Until.AddDays(-1) : lease.Until
        }).Append(new HouseholdMember
        {
            PersonId = people[3].Id,
            HouseholdId = lease.HouseholdId,
            From = lease.Until.AddDays(1),
            Until = lease.Until.AddDays(5)
        }).ToArray();
        db.AddRange(people);
        db.AddRange(periods);
        await db.SaveChangesAsync();

        using var manager = factory.Client(ApiFactory.ManagerOid);
        var draft = await CreateContinuingRenewalAsync(manager, lease);
        using var activated = await manager.PostAsync($"{LeaseDraftsPath}/{draft.Id}/activate", null);
        Assert.Equal(HttpStatusCode.Created, activated.StatusCode);

        var peopleIds = people.Select(p => p.Id).ToArray();
        var saved = await db.Members.AsNoTracking().Where(m => peopleIds.Contains(m.PersonId)).ToListAsync();
        foreach (var original in periods)
        {
            var stored = Assert.Single(saved, p => p.Id == original.Id);
            Assert.Equal((original.PersonId, original.HouseholdId, original.From, original.Until),
                (stored.PersonId, stored.HouseholdId, stored.From, stored.Until));
            Assert.Equal(original.Version, stored.Version);
        }
        var ids = periods.Select(p => p.Id).ToHashSet();
        var continued = Assert.Single(saved, p => !ids.Contains(p.Id));
        Assert.Equal((people[0].Id, lease.HouseholdId, draft.From, (DateOnly?)draft.Until),
            (continued.PersonId, continued.HouseholdId, continued.From, continued.Until));
    }

    [Fact]
    public async Task RenewalActivationRechecksContactAfterWaitingForDeletion()
    {
        await using var holderScope = factory.Services.CreateAsyncScope();
        await using var observerScope = factory.Services.CreateAsyncScope();
        var db = holderScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var observer = observerScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var lease = await db.Leases.AsNoTracking().SingleAsync(l => l.UnitId == factory.UnitId);
        var person = new Person
        {
            DisplayName = "Concurrent renewal contact",
            Email = "concurrent-renewal@example.invalid",
            Phone = SyntheticContacts.Phone
        };
        var period = new HouseholdMember
        {
            PersonId = person.Id,
            HouseholdId = lease.HouseholdId,
            From = lease.From,
            Until = lease.Until
        };
        db.AddRange(person, period);
        await db.SaveChangesAsync();
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var draft = await CreateContinuingRenewalAsync(manager, lease);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        Task<HttpResponseMessage> pending;
        var blocked = false;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await holderScope.ServiceProvider.GetRequiredService<Access>().LockActivePersonAsync(person.Id, ct);
            var holder = await db.Database.SqlQuery<short>($"SELECT @@SPID AS [Value]").SingleAsync(ct);
            pending = manager.PostAsync($"{LeaseDraftsPath}/{draft.Id}/activate", null, ct);
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!pending.IsCompleted && DateTime.UtcNow < deadline)
            {
                blocked = await observer.Database.SqlQuery<int>($"""
                    SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests AS r
                    CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) AS s
                    WHERE r.blocking_session_id = {holder}
                      AND s.text LIKE N'%FROM [[]People] WITH (UPDLOCK, HOLDLOCK)%'
                    """).SingleAsync(ct) == 1;
                if (blocked) break;
                await Task.Delay(25, ct);
            }
            person.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        using var activated = await pending;
        Assert.True(blocked, "Activation must wait on the contact lock after reading eligible candidates.");
        Assert.Equal(HttpStatusCode.Created, activated.StatusCode);
        var unchanged = Assert.Single(await observer.Members.AsNoTracking().Where(m => m.PersonId == person.Id).ToListAsync(ct));
        Assert.Equal(period.Id, unchanged.Id);
        Assert.Equal(period.Version, unchanged.Version);
    }

    private async Task<LeaseDraftResponse> CreateContinuingRenewalAsync(HttpClient client, Lease lease)
    {
        using var response = await client.PostAsJsonAsync(
            $"/api/v1/buildings/{factory.BuildingId}/leases/{lease.Id}/renewal-drafts",
            new LeaseRenewalRequest(lease.Until, lease.Until.AddMonths(1), lease.MonthlyRent) { ContinueMemberships = true });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return Assert.IsType<LeaseDraftResponse>(await response.Content.ReadFromJsonAsync<LeaseDraftResponse>());
    }

    private string LeaseDraftsPath => $"/api/v1/buildings/{factory.BuildingId}/lease-drafts";

    private async Task<LeaseDraftResponse> CreateLeaseDraftAsync(HttpClient client, Guid unitId, DateOnly from, DateOnly until)
    {
        using var response = await client.PostAsJsonAsync(LeaseDraftsPath,
            new LeaseDraftRequest(unitId, factory.HouseholdId, from, until, 825));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var draft = Assert.IsType<LeaseDraftResponse>(await response.Content.ReadFromJsonAsync<LeaseDraftResponse>());
        Assert.Equal($"{LeaseDraftsPath}/{draft.Id}", response.Headers.Location?.OriginalString);
        return draft;
    }

    private async Task<Unit> IntegrityUnitAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var unit = new Unit
        {
            BuildingId = factory.BuildingId,
            FloorId = factory.FloorId,
            Number = $"I-{Guid.NewGuid():N}"[..30],
            Area = 1,
            Width = 1,
            Height = 1
        };
        db.Units.Add(unit);
        await db.SaveChangesAsync();
        return unit;
    }
}
