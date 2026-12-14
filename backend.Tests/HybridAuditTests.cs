using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task HybridAuditShowsDistinctCorrelatedRecordsInAuthorizedViewer()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var created = await manager.PostAsJsonAsync("/api/v1/announcements", new
        {
            buildingId = factory.BuildingId,
            title = "PRIVATE hybrid title",
            body = "PRIVATE hybrid body",
            publishAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            expiresAt = DateTimeOffset.UtcNow.AddDays(1)
        });
        created.EnsureSuccessStatusCode();
        var correlation = Assert.Single(created.Headers.GetValues("X-Correlation-ID"));
        var result = await manager.GetFromJsonAsync<Page<AuditView>>(
            $"/api/v1/audit?buildingId={factory.BuildingId}&search={Uri.EscapeDataString(correlation)}", Json);
        Assert.Equal(2, result!.Total);
        Assert.Contains(result.Items, a => a.Action == "announcement.created");
        var database = Assert.Single(result.Items, a => a.Action == "database.Announcement.inserted");
        Assert.All(result.Items, a =>
        {
            Assert.Equal(correlation, a.CorrelationId);
            Assert.Equal("Account", a.ActorType);
            Assert.Equal("Success", a.Outcome);
            Assert.NotNull(a.ActorId);
            Assert.Equal(factory.BuildingId, a.BuildingId);
            Assert.Equal(TimeSpan.Zero, a.At.Offset);
            Assert.DoesNotContain("PRIVATE", a.ChangesJson);
        });
        Assert.Single(result.Items.Select(a => a.ResourceId).Distinct());
        using var payload = JsonDocument.Parse(database.ChangesJson);
        Assert.Equal("DatabaseTrigger", payload.RootElement.GetProperty("source").GetString());
        Assert.Equal(JsonValueKind.Null, payload.RootElement.GetProperty("changes")[0].GetProperty("before").ValueKind);
        Assert.Equal("[redacted]", payload.RootElement.GetProperty("changes")[0].GetProperty("after").GetProperty("Body").GetString());
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(
            $"/api/v1/audit?buildingId={factory.BuildingId}&search={Uri.EscapeDataString(correlation)}")).StatusCode);
    }

    [Fact]
    public async Task DatabaseAuditCapturesMultiRowSqlChangesAndRollsBackWithTheWrite()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var first = HybridAnnouncement(factory.BuildingId);
        var second = HybridAnnouncement(factory.BuildingId);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [Announcements] ([Id], [BuildingId], [Title], [Body], [PublishAt], [ExpiresAt], [Published], [Expired])
            VALUES ({first.Id}, {first.BuildingId}, {first.Title}, {first.Body}, {first.PublishAt}, {first.ExpiresAt}, 0, 0),
                   ({second.Id}, {second.BuildingId}, {second.Title}, {second.Body}, {second.PublishAt}, {second.ExpiresAt}, 0, 0);
            """);
        var inserted = await db.Audit.AsNoTracking().Where(a =>
            (a.ResourceId == first.Id || a.ResourceId == second.Id) && a.Action == "database.Announcement.inserted").ToListAsync();
        Assert.Equal(2, inserted.Count);
        Assert.StartsWith("sql:", Assert.Single(inserted.Select(a => a.CorrelationId).Distinct()));
        Assert.All(inserted, a =>
        {
            Assert.Equal("Unknown", a.ActorType);
            Assert.Null(a.ActorId);
            Assert.DoesNotContain("PRIVATE", a.ChangesJson);
        });
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [Announcements] SET [Published] = 1, [Body] = N'PRIVATE SQL body'
            WHERE [Id] IN ({first.Id}, {second.Id});
            """);
        var changed = await db.Audit.AsNoTracking().Where(a =>
            (a.ResourceId == first.Id || a.ResourceId == second.Id) && a.Action == "database.Announcement.updated").ToListAsync();
        Assert.Equal(2, changed.Count);
        Assert.StartsWith("sql:", Assert.Single(changed.Select(a => a.CorrelationId).Distinct()));
        Assert.All(changed, a =>
        {
            Assert.Equal("Unknown", a.ActorType);
            Assert.Null(a.ActorId);
            Assert.Equal(factory.BuildingId, a.BuildingId);
            Assert.Equal("Success", a.Outcome);
            Assert.Equal(TimeSpan.Zero, a.At.Offset);
            Assert.DoesNotContain("PRIVATE", a.ChangesJson);
            using var payload = JsonDocument.Parse(a.ChangesJson);
            var delta = payload.RootElement.GetProperty("changes")[0];
            Assert.False(delta.GetProperty("before").GetProperty("Published").GetBoolean());
            Assert.True(delta.GetProperty("after").GetProperty("Published").GetBoolean());
        });
        var count = await db.Audit.CountAsync();
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [Announcements] SET [Published] = 0 WHERE [Id] IN ({first.Id}, {second.Id});
                """);
            Assert.Equal(count + 2, await db.Audit.CountAsync());
            await transaction.RollbackAsync();
        }
        Assert.Equal(count, await db.Audit.CountAsync());
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [Announcements] SET [Published] = 0 WHERE [Id] = {Guid.NewGuid()};
            DELETE FROM [Announcements] WHERE [Id] IN ({first.Id}, {second.Id});
            """);
        Assert.Equal(count + 2, await db.Audit.CountAsync());
        var deleted = await db.Audit.AsNoTracking().Where(a =>
            (a.ResourceId == first.Id || a.ResourceId == second.Id) && a.Action == "database.Announcement.deleted").ToListAsync();
        Assert.Equal(2, deleted.Count);
        Assert.All(deleted, a =>
        {
            using var payload = JsonDocument.Parse(a.ChangesJson);
            var delta = payload.RootElement.GetProperty("changes")[0];
            Assert.Equal(JsonValueKind.Object, delta.GetProperty("before").ValueKind);
            Assert.Equal(JsonValueKind.Null, delta.GetProperty("after").ValueKind);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DatabaseAuditContextIsClearedAfterSuccessfulAndFailedSaves(bool asynchronous)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var actor = await db.Accounts.Where(a => a.ObjectId == ApiFactory.ManagerOid).Select(a => a.Id).SingleAsync();
        await db.Database.OpenConnectionAsync();
        try
        {
            var entity = HybridAnnouncement(factory.BuildingId);
            var correlation = $"hybrid-{Guid.NewGuid():N}";
            db.Announcements.Add(entity);
            db.Audit.Add(new AuditEntry
            {
                ActorId = actor,
                ActorType = "Account",
                BuildingId = factory.BuildingId,
                Action = "announcement.created",
                ResourceId = entity.Id,
                CorrelationId = correlation,
                At = DateTimeOffset.UtcNow
            });
            if (asynchronous) await db.SaveChangesAsync();
            else db.SaveChanges();
            var row = await db.Audit.SingleAsync(a => a.ResourceId == entity.Id && a.Action.StartsWith("database."));
            Assert.Equal(actor, row.ActorId);
            Assert.Equal(correlation, row.CorrelationId);
            Assert.Null(await db.Database.SqlQueryRaw<string?>(
                "SELECT CONVERT(nvarchar(4000), SESSION_CONTEXT(N'BuildingOperations.AuditContext')) AS [Value]").SingleAsync());

            entity.ExpiresAt = entity.PublishAt;
            await Assert.ThrowsAsync<DbUpdateException>(async () =>
            {
                if (asynchronous) await db.SaveChangesAsync();
                else db.SaveChanges();
            });
            Assert.Null(await db.Database.SqlQueryRaw<string?>(
                "SELECT CONVERT(nvarchar(4000), SESSION_CONTEXT(N'BuildingOperations.AuditContext')) AS [Value]").SingleAsync());
            db.ChangeTracker.Clear();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [Announcements] SET [Published] = 1 WHERE [Id] = {entity.Id};
                """);
            var external = await db.Audit.SingleAsync(a => a.ResourceId == entity.Id && a.Action == "database.Announcement.updated");
            Assert.Null(external.ActorId);
            Assert.Equal("Unknown", external.ActorType);
            Assert.NotEqual(correlation, external.CorrelationId);
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    [Fact]
    public async Task DatabaseAuditSupportsExplicitSqlCorrelationAndRejectsInvalidMetadata()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var entity = HybridAnnouncement(factory.BuildingId);
        db.Announcements.Add(entity);
        await db.SaveChangesAsync();
        await db.Database.OpenConnectionAsync();
        try
        {
            const string correlation = "hybrid-explicit-sql";
            const string metadata = """{"actorType":"System","correlationId":"hybrid-explicit-sql"}""";
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                EXEC sys.sp_set_session_context @key=N'BuildingOperations.AuditContext',
                    @value={metadata};
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE [Announcements] SET [Published] = 1 WHERE [Id] = {entity.Id}");
            var row = await db.Audit.SingleAsync(a => a.CorrelationId == correlation);
            Assert.Equal("System", row.ActorType);
            Assert.Null(row.ActorId);
            foreach (var invalid in new[]
            {
                "not-json", "[]", """{"actorType":"Invalid"}""",
                """{"actorType":"Account","actorId":"not-a-guid"}""",
                """{"actorType":"Account","actorId":"00000000-0000-0000-0000-000000000001suffix"}""",
                """{"actorType":"System","actorId":"00000000-0000-0000-0000-000000000001"}""",
                """{"actorType":"System","correlationId":{}}""",
                """{"actorType":"System","correlationId":123}""",
                """{"actorType":"System","actorType":"Account"}""",
                """{"actorType":"System","correlationId":" "}""",
                JsonSerializer.Serialize(new { actorType = "System", correlationId = new string('x', 101) })
            })
            {
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"EXEC sys.sp_set_session_context @key=N'BuildingOperations.AuditContext', @value={invalid};");
                var failure = await Record.ExceptionAsync(() => db.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE [Announcements] SET [Published] = 0 WHERE [Id] = {entity.Id}"));
                Assert.True(failure is SqlException, $"Invalid context was not rejected: {invalid}");
                Assert.True(await db.Announcements.Where(a => a.Id == entity.Id).Select(a => a.Published).SingleAsync());
            }
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("""
                EXEC sys.sp_set_session_context @key=N'BuildingOperations.AuditContext', @value=NULL;
                """);
            await db.Database.CloseConnectionAsync();
        }
    }

    [Fact]
    public async Task DatabaseAuditRestrictsCrossBuildingChangesToTheGlobalViewer()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var entity = HybridAnnouncement(factory.BuildingId);
        db.Announcements.Add(entity);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [Announcements] SET [BuildingId] = {factory.OtherBuildingId} WHERE [Id] = {entity.Id};
            """);
        var audit = await db.Audit.SingleAsync(a => a.ResourceId == entity.Id && a.Action == "database.Announcement.updated");
        Assert.Null(audit.BuildingId);
        using var admin = factory.Client(ApiFactory.AdminOid);
        var global = await admin.GetFromJsonAsync<Page<AuditView>>(
            $"/api/v1/audit?entityId={entity.Id}&action=database.Announcement.updated", Json);
        Assert.Equal(audit.Id, Assert.Single(global!.Items).Id);
        foreach (var (oid, building) in new[]
        {
            (ApiFactory.ManagerOid, factory.BuildingId), (ApiFactory.OutsiderOid, factory.OtherBuildingId)
        })
        {
            using var manager = factory.Client(oid);
            var scoped = await manager.GetFromJsonAsync<Page<AuditView>>(
                $"/api/v1/audit?buildingId={building}&entityId={entity.Id}&action=database.Announcement.updated", Json);
            Assert.Empty(scoped!.Items);
        }
    }

    [Fact]
    public async Task DatabaseAuditFailureRejectsItsAssociatedDomainWrite()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var entity = HybridAnnouncement(factory.BuildingId);
        db.Announcements.Add(entity);
        await db.SaveChangesAsync();
        var count = await db.Audit.CountAsync();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER [TR_Test_RejectAudit] ON [Audit] AFTER INSERT AS
            BEGIN
                THROW 51002, 'Synthetic audit storage rejection.', 1;
            END
            """);
        try
        {
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE [Announcements] SET [Published] = 1 WHERE [Id] = {entity.Id}"));
            Assert.False(await db.Announcements.Where(a => a.Id == entity.Id).Select(a => a.Published).SingleAsync());
            Assert.Equal(count, await db.Audit.CountAsync());
        }
        finally { await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [TR_Test_RejectAudit];"); }
    }

    [Fact]
    public async Task DatabaseAuditContextCleanupIgnoresRequestCancellation()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var entity = HybridAnnouncement(factory.BuildingId);
        db.Announcements.Add(entity);
        db.Audit.Add(new AuditEntry
        {
            ActorType = "System",
            BuildingId = factory.BuildingId,
            Action = "announcement.created",
            ResourceId = entity.Id,
            CorrelationId = "hybrid-cancelled",
            At = DateTimeOffset.UtcNow
        });
        await db.Database.OpenConnectionAsync();
        try
        {
            using var cancellation = new CancellationTokenSource();
            db.SavingChanges += (_, _) => cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.SaveChangesAsync(cancellation.Token));
            Assert.Null(await db.Database.SqlQueryRaw<string?>(
                "SELECT CONVERT(nvarchar(4000), SESSION_CONTEXT(N'BuildingOperations.AuditContext')) AS [Value]").SingleAsync());
            Assert.False(await db.Audit.AnyAsync(a => a.CorrelationId == "hybrid-cancelled"));
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    private static Announcement HybridAnnouncement(Guid buildingId) => new()
    {
        BuildingId = buildingId,
        Title = "PRIVATE title",
        Body = "PRIVATE body",
        PublishAt = DateTimeOffset.UtcNow.AddMinutes(-1),
        ExpiresAt = DateTimeOffset.UtcNow.AddDays(1)
    };
}
