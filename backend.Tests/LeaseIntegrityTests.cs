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
            db.Leases.Add(new Lease { UnitId = unit.Id, HouseholdId = factory.HouseholdId,
                From = from, Until = from.AddDays(10), Cancelled = cancelled });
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
                    new { unitId = unit.Id, displayName = "Integrity resident", householdName = "Integrity household",
                        email = "integrity@example.invalid", phone = SyntheticContacts.Phone, from, until, monthlyRent = 0 });
            if (writer == "activate")
            {
                var draft = await CreateLeaseDraftAsync(client, unit.Id, from, until);
                return () => client.PostAsync($"{LeaseDraftsPath}/{draft.Id}/activate", null);
            }
            var lease = new Lease { UnitId = unit.Id, HouseholdId = factory.HouseholdId,
                From = from.AddDays(ordinal * 30), Until = until.AddDays(ordinal * 30), Cancelled = writer == "reactivate" };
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
                holderDb.Leases.Add(new Lease { Id = draft.Id, UnitId = unit.Id, HouseholdId = draft.HouseholdId,
                    From = from, Until = until, MonthlyRent = draft.MonthlyRent });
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
        var unit = new Unit { BuildingId = factory.BuildingId, FloorId = factory.FloorId,
            Number = $"I-{Guid.NewGuid():N}"[..30], Area = 1, Width = 1, Height = 1 };
        db.Units.Add(unit);
        await db.SaveChangesAsync();
        return unit;
    }
}
