using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task SharedSaveOwnsAnExplicitTransactionOnlyWhenNeeded()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var changes = scope.ServiceProvider.GetRequiredService<Changes>();
        var floor = await db.Floors.SingleAsync(f => f.Id == factory.FloorId);
        IDbContextTransaction? observed = null;
        IsolationLevel? isolation = null;
        db.SavingChanges += (_, _) =>
        {
            observed = db.Database.CurrentTransaction;
            isolation = observed?.GetDbTransaction().IsolationLevel;
        };

        floor.Name = "Committed floor name";
        await changes.SaveAsync(default);
        Assert.NotNull(observed);
        Assert.Equal(IsolationLevel.ReadCommitted, isolation);
        Assert.Null(db.Database.CurrentTransaction);

        await using var callerTransaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        floor.Name = "Rolled back floor name";
        await changes.SaveAsync(default);
        Assert.Same(callerTransaction, observed);
        Assert.Same(callerTransaction, db.Database.CurrentTransaction);
        Assert.Equal(IsolationLevel.Serializable, isolation);
        await callerTransaction.RollbackAsync();
        Assert.Equal("Committed floor name",
            await db.Floors.Where(f => f.Id == floor.Id).Select(f => f.Name).SingleAsync());
    }

    [Fact]
    public async Task RepairTransitionRollsBackBusinessHistoryAuditAndOutboxOnSqlFailure()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var id = factory.WorkOrderId;
        var version = await db.WorkOrders.Where(w => w.Id == id).Select(w => w.Version).SingleAsync();
        var path = $"/api/v1/work-orders/{id}/transitions";
        var request = new { status = "Triaged", version };

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER [TR_Test_RejectStatusHistory] ON [History] AFTER INSERT AS
            BEGIN
                THROW 51002, 'Synthetic status history write failure.', 1;
            END
            """);
        try
        {
            using var rejected = await manager.PostAsJsonAsync(path, request);
            var problem = await ReadProblemAsync(rejected, HttpStatusCode.InternalServerError);
            Assert.Equal("internal_error", problem.GetProperty("title").GetString());
            Assert.DoesNotContain("Synthetic status history", problem.GetRawText());
            Assert.Equal(WorkStatus.Submitted,
                await db.WorkOrders.Where(w => w.Id == id).Select(w => w.Status).SingleAsync());
            Assert.False(await db.History.AnyAsync(h => h.WorkOrderId == id));
            Assert.False(await db.Outbox.AnyAsync(o => o.ResourceId == id));

            var audit = Assert.Single(await db.Audit.Where(a => a.ResourceId == id && a.Outcome == "Failure").ToListAsync());
            Assert.Equal("work_order.transitioned", audit.Action);
            Assert.Equal("Failure", audit.Outcome);
            Assert.Equal(problem.GetProperty("traceId").GetString(), audit.CorrelationId);
            using var auditDetails = JsonDocument.Parse(audit.ChangesJson!);
            Assert.False(auditDetails.RootElement.GetProperty("committed").GetBoolean());
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [TR_Test_RejectStatusHistory];");
        }

        using var accepted = await manager.PostAsJsonAsync(path, request);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(WorkStatus.Triaged,
            await db.WorkOrders.Where(w => w.Id == id).Select(w => w.Status).SingleAsync());
        Assert.Equal(WorkStatus.Triaged,
            (await db.History.SingleAsync(h => h.WorkOrderId == id)).Status);
        Assert.Equal("work_order.updated", (await db.Outbox.SingleAsync(o => o.ResourceId == id)).Kind);
        var success = await db.Audit.SingleAsync(a => a.ResourceId == id && a.Outcome == "Success" && a.Action == "work_order.transitioned");
        Assert.Equal("work_order.transitioned", success.Action);
        Assert.Equal(Assert.Single(accepted.Headers.GetValues("X-Correlation-ID")), success.CorrelationId);
    }
}
