using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Theory]
    [InlineData(true, WorkStatus.Submitted)]
    [InlineData(false, WorkStatus.Triaged)]
    [InlineData(false, WorkStatus.Assigned)]
    public async Task StaffCanRejectBeforeWorkStartsWithScopeConcurrencyAndHistoryEnforced(bool administrator, WorkStatus status)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.Status = status;
        work.TechnicianId = factory.TechnicianId;
        await db.SaveChangesAsync();
        var path = $"/api/v1/work-orders/{work.Id}/transitions";
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        using var otherBuildingManager = factory.Client(ApiFactory.OutsiderOid);
        using var staff = factory.Client(administrator ? ApiFactory.AdminOid : ApiFactory.ManagerOid);
        foreach (var denied in new[] { resident, technician })
            Assert.Equal(HttpStatusCode.Forbidden,
                (await denied.PostAsJsonAsync(path, new { status = "Cancelled", version = work.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await otherBuildingManager.PostAsJsonAsync(path, new { status = "Cancelled", version = work.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await staff.PostAsJsonAsync(path, new { status = "Cancelled", version = new byte[8] })).StatusCode);

        work = await Move(staff, work, "Cancelled");
        Assert.Equal(WorkStatus.Cancelled, work.Status);
        Assert.Equal(HttpStatusCode.Conflict,
            (await staff.PostAsJsonAsync(path, new { status = "Triaged", version = work.Version })).StatusCode);
        Assert.Single(await db.History.Where(h => h.WorkOrderId == work.Id && h.Status == WorkStatus.Cancelled).ToListAsync());
        Assert.Single(await db.Audit.Where(a => a.ResourceId == work.Id && a.Action == "work_order.rejected").ToListAsync());
        Assert.True(await db.Outbox.AnyAsync(o => o.ResourceId == work.Id && o.RecipientId == factory.ResidentId &&
            o.Kind == "work_order.updated"));
    }

    [Fact]
    public async Task ExpiredReopeningIsDeniedBeforeTheWorkerRunsAndOtherResidentsCannotConfirm()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.Status = WorkStatus.Resolved;
        work.ResolvedAt = DateTimeOffset.UtcNow.AddDays(-8);
        work.AutoCloseAt = work.ResolvedAt.Value.AddHours(72);
        var person = new Person { DisplayName = "Another synthetic resident" };
        var account = new UserAccount { ObjectId = Guid.NewGuid(), PersonId = person.Id };
        db.People.Add(person);
        db.Accounts.Add(account);
        db.Roles.Add(new RoleAssignment { UserAccountId = account.Id, Role = Role.Resident, BuildingId = work.BuildingId });
        await db.SaveChangesAsync();
        using var otherResident = factory.Client(account.ObjectId);
        foreach (var status in new[] { "Closed", "InProgress" })
            Assert.Equal(HttpStatusCode.NotFound,
                (await otherResident.PostAsJsonAsync($"/api/v1/work-orders/{work.Id}/transitions",
                    new { status, version = work.Version })).StatusCode);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var detail = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/work-orders/{work.Id}");
        Assert.False(detail.GetProperty("canReopen").GetBoolean());
        var response = await resident.PostAsJsonAsync($"/api/v1/work-orders/{work.Id}/transitions",
            new { status = "InProgress", version = work.Version });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("reopen_window_expired", error.GetProperty("title").GetString());
        await db.Entry(work).ReloadAsync();
        Assert.Equal(WorkStatus.Resolved, work.Status);
        await scope.ServiceProvider.GetRequiredService<ScheduledOperations>().RunAsync(default);
        Assert.Equal(WorkStatus.Closed, work.Status);
    }

    [Fact]
    public async Task AutoClosePreservesSevenDaysEvenForExistingThreeDayDeadlinesAndNotifiesOnce()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var now = DateTimeOffset.UtcNow;
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.Status = WorkStatus.Resolved;
        work.ResolvedAt = now.AddDays(-6);
        work.AutoCloseAt = now.AddDays(-3);
        await db.SaveChangesAsync();
        var jobs = scope.ServiceProvider.GetRequiredService<ScheduledOperations>();
        await jobs.RunAsync(default);
        Assert.Equal(WorkStatus.Resolved, work.Status);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var detail = await resident.GetFromJsonAsync<JsonElement>($"/api/v1/work-orders/{work.Id}");
        Assert.True(detail.GetProperty("canReopen").GetBoolean());

        jobs = new ScheduledOperations(db, new WorkOrderClock(now.AddDays(1)),
            scope.ServiceProvider.GetRequiredService<ReadCache>());
        await jobs.RunAsync(default);
        await jobs.RunAsync(default);
        Assert.Equal(WorkStatus.Closed, work.Status);
        Assert.Single(await db.History.Where(h => h.WorkOrderId == work.Id && h.Status == WorkStatus.Closed).ToListAsync());
        Assert.Single(await db.Outbox.Where(o => o.ResourceId == work.Id && o.Kind == "work_order.closed").ToListAsync());
    }

    private sealed class WorkOrderClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
