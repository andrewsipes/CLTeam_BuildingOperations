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
    [InlineData(true)]
    [InlineData(false)]
    public async Task AssigningTechnicianStartsTheHandoffAndKeepsAuthoredNotesPrivate(bool administrator)
    {
        using var staff = factory.Client(administrator ? ApiFactory.AdminOid : ApiFactory.ManagerOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var work = await db.WorkOrders.AsNoTracking().SingleAsync(w => w.Id == factory.WorkOrderId);
        work = await Move(staff, work, "Triaged");
        var previousVersion = Convert.ToBase64String(work.Version);
        var path = $"/api/v1/work-orders/{work.Id}";
        var assignment = await staff.PutAsJsonAsync(path + "/assignment",
            new { technicianId = factory.TechnicianId, version = work.Version });
        assignment.EnsureSuccessStatusCode();
        work = (await assignment.Content.ReadFromJsonAsync<WorkOrder>(Json))!;
        Assert.Equal(WorkStatus.Assigned, work.Status);
        Assert.NotEqual(previousVersion, Convert.ToBase64String(work.Version));
        var detail = await technician.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(factory.TechnicianId, detail.GetProperty("assignedTechnician").GetProperty("id").GetGuid());
        Assert.Equal("Synthetic Technician", detail.GetProperty("assignedTechnician").GetProperty("displayName").GetString());
        var assigned = Assert.Single(detail.GetProperty("history").EnumerateArray(),
            h => h.GetProperty("status").GetString() == "Assigned");
        Assert.Equal(administrator ? "Synthetic Administrator" : "Synthetic BuildingManager",
            assigned.GetProperty("actorName").GetString());
        Assert.Single(await db.Audit.Where(a => a.ResourceId == work.Id && a.Action == "work_order.assigned").ToListAsync());
        Assert.Single(await db.Outbox.Where(o => o.ResourceId == work.Id && o.RecipientId == factory.TechnicianId &&
            o.Kind == "work_order.assigned").ToListAsync());
        Assert.True(await db.Outbox.AnyAsync(o => o.ResourceId == work.Id && o.RecipientId == factory.ResidentId &&
            o.Kind == "work_order.updated"));

        (await technician.PostAsJsonAsync(path + "/internal-notes", new { text = "Private technician diagnosis" })).EnsureSuccessStatusCode();
        (await technician.PostAsJsonAsync(path + "/comments", new { text = "Technician progress update" })).EnsureSuccessStatusCode();
        var notes = await technician.GetFromJsonAsync<JsonElement>(path + "/internal-notes");
        Assert.Equal("Synthetic Technician", Assert.Single(notes.GetProperty("items").EnumerateArray()).GetProperty("authorName").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync(path + "/internal-notes")).StatusCode);
        detail = await resident.GetFromJsonAsync<JsonElement>(path);
        Assert.DoesNotContain("Private technician diagnosis", detail.ToString());
        Assert.Equal("Synthetic Technician", detail.GetProperty("assignedTechnician").GetProperty("displayName").GetString());
        Assert.Equal("Synthetic Technician", Assert.Single(detail.GetProperty("comments").EnumerateArray()).GetProperty("authorName").GetString());

        foreach (var status in new[] { "InProgress", "OnHold", "InProgress", "Resolved" })
            work = await Move(technician, work, status);
        Assert.Equal(WorkStatus.Resolved, work.Status);
        Assert.Single(await db.History.Where(h => h.WorkOrderId == work.Id && h.Status == WorkStatus.Assigned).ToListAsync());
    }

    [Fact]
    public async Task ReassignmentRejectsStaleWritesAndDoesNotDuplicateAssignedHistory()
    {
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var originalTechnician = factory.Client(ApiFactory.TechnicianOid);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var person = new Person
        {
            DisplayName = "Replacement synthetic technician",
            Email = "replacement@example.invalid",
            Phone = SyntheticContacts.Phone
        };
        var replacement = new UserAccount { PersonId = person.Id, ObjectId = Guid.NewGuid() };
        db.People.Add(person);
        db.Accounts.Add(replacement);
        db.Roles.Add(new RoleAssignment { UserAccountId = replacement.Id, Role = Role.Technician, BuildingId = factory.BuildingId });
        await db.SaveChangesAsync();
        var work = await db.WorkOrders.AsNoTracking().SingleAsync(w => w.Id == factory.WorkOrderId);
        work = await Move(manager, work, "Triaged");
        var staleVersion = work.Version;
        var path = $"/api/v1/work-orders/{work.Id}";
        var response = await manager.PutAsJsonAsync(path + "/assignment",
            new { technicianId = factory.TechnicianId, version = work.Version });
        response.EnsureSuccessStatusCode();
        work = (await response.Content.ReadFromJsonAsync<WorkOrder>(Json))!;
        await ReadProblemAsync(await manager.PutAsJsonAsync(path + "/assignment",
            new { technicianId = factory.TechnicianId, version = staleVersion }), HttpStatusCode.Conflict);
        response = await manager.PutAsJsonAsync(path + "/assignment",
            new { technicianId = replacement.Id, version = staleVersion });
        await ReadProblemAsync(response, HttpStatusCode.Conflict);
        var saved = await db.WorkOrders.AsNoTracking().SingleAsync(w => w.Id == work.Id);
        Assert.Equal(factory.TechnicianId, saved.TechnicianId);
        Assert.Single(await db.Audit.Where(a => a.ResourceId == work.Id && a.Action == "work_order.assigned" &&
            a.Outcome == "Success").ToListAsync());
        Assert.Equal(2, await db.Audit.CountAsync(a => a.ResourceId == work.Id && a.Action == "work_order.assigned" &&
            a.Outcome == "Failure"));
        Assert.False(await db.Outbox.AnyAsync(o => o.ResourceId == work.Id && o.RecipientId == replacement.Id));

        response = await manager.PutAsJsonAsync(path + "/assignment",
            new { technicianId = replacement.Id, version = work.Version });
        response.EnsureSuccessStatusCode();
        saved = (await response.Content.ReadFromJsonAsync<WorkOrder>(Json))!;
        Assert.Equal(WorkStatus.Assigned, saved.Status);
        Assert.Equal(replacement.Id, saved.TechnicianId);
        Assert.Single(await db.History.Where(h => h.WorkOrderId == work.Id && h.Status == WorkStatus.Assigned).ToListAsync());
        Assert.Equal(2, await db.Audit.CountAsync(a => a.ResourceId == work.Id && a.Action == "work_order.assigned" &&
            a.Outcome == "Success"));
        Assert.Equal(HttpStatusCode.NotFound, (await originalTechnician.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await originalTechnician.GetAsync(path + "/internal-notes")).StatusCode);
        using var replacementClient = factory.Client(replacement.ObjectId);
        Assert.Equal(HttpStatusCode.OK, (await replacementClient.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task InvalidAndUnauthorizedAssignmentCannotChangeTheTicket()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.Status = WorkStatus.Triaged;
        work.TechnicianId = factory.TechnicianId;
        await db.SaveChangesAsync();
        var priorSuccessCount = await db.Audit.CountAsync(a => a.ResourceId == work.Id && a.Outcome == "Success");
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        var path = $"/api/v1/work-orders/{work.Id}/assignment";
        var assignment = new { technicianId = factory.TechnicianId, version = work.Version };
        foreach (var denied in new[] { resident, technician })
            await ReadProblemAsync(await denied.PutAsJsonAsync(path, assignment), HttpStatusCode.Forbidden);
        await ReadProblemAsync(await outsider.PutAsJsonAsync(path, assignment), HttpStatusCode.NotFound);
        await ReadProblemAsync(await manager.PutAsJsonAsync(path,
            new { technicianId = factory.ResidentId, version = work.Version }), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await manager.PutAsJsonAsync(path,
            new { technicianId = factory.TechnicianId, version = new byte[8] }), HttpStatusCode.Conflict);
        await db.Entry(work).ReloadAsync();
        Assert.Equal(WorkStatus.Triaged, work.Status);
        Assert.Equal(factory.TechnicianId, work.TechnicianId);
        Assert.False(await db.History.AnyAsync(h => h.WorkOrderId == work.Id));
        Assert.Equal(priorSuccessCount, await db.Audit.CountAsync(a => a.ResourceId == work.Id && a.Outcome == "Success"));
        Assert.False(await db.Outbox.AnyAsync(o => o.ResourceId == work.Id));
    }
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
        Assert.Equal(administrator ? HttpStatusCode.Conflict : HttpStatusCode.OK,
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
        var person = new Person
        {
            DisplayName = "Another synthetic resident",
            Email = "another@example.invalid",
            Phone = SyntheticContacts.Phone
        };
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
            scope.ServiceProvider.GetRequiredService<ReadCache>(),
            scope.ServiceProvider.GetRequiredService<AuditFailureWriter>());
        await jobs.RunAsync(default);
        await jobs.RunAsync(default);
        Assert.Equal(WorkStatus.Closed, work.Status);
        Assert.Single(await db.History.Where(h => h.WorkOrderId == work.Id && h.Status == WorkStatus.Closed).ToListAsync());
        Assert.Single(await db.Outbox.Where(o => o.ResourceId == work.Id && o.Kind == "work_order.closed").ToListAsync());
    }

    [Fact]
    public async Task BuildingManagerCanOverrideAllDistinctStatusPairsWithHistoryAuditAndReporterNotification()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        var managerId = await db.Accounts.Where(a => a.ObjectId == ApiFactory.ManagerOid).Select(a => a.Id).SingleAsync();
        using var manager = factory.Client(ApiFactory.ManagerOid);
        foreach (var from in Enum.GetValues<WorkStatus>())
            foreach (var target in Enum.GetValues<WorkStatus>().Where(status => status != from))
            {
                await db.Entry(work).ReloadAsync();
                work.Status = from;
                work.TechnicianId = factory.TechnicianId;
                work.ResolvedAt = from is WorkStatus.Resolved or WorkStatus.Closed ? DateTimeOffset.UtcNow.AddDays(-8) : null;
                work.AutoCloseAt = from == WorkStatus.Resolved ? work.ResolvedAt!.Value.AddDays(7) : null;
                await db.SaveChangesAsync();
                var oldVersion = Convert.ToBase64String(work.Version);
                var resolvedAt = work.ResolvedAt;
                var historyCount = await db.History.CountAsync(h => h.WorkOrderId == work.Id);
                var notificationCount = await db.Outbox.CountAsync(o => o.ResourceId == work.Id);
                var auditCount = await db.Audit.CountAsync(a => a.ResourceId == work.Id && a.Outcome == "Success" &&
                    a.ActorId == managerId && a.Action.StartsWith("work_order."));
                var before = DateTimeOffset.UtcNow;

                var saved = await Move(manager, work, target.ToString());
                Assert.Equal(target, saved.Status);
                Assert.NotEqual(oldVersion, Convert.ToBase64String(saved.Version));
                Assert.Equal(historyCount + 1, await db.History.CountAsync(h => h.WorkOrderId == work.Id));
                var history = await db.History.Where(h => h.WorkOrderId == work.Id).OrderByDescending(h => h.At).FirstAsync();
                Assert.Equal(target, history.Status);
                Assert.Equal(managerId, history.ActorId);
                Assert.Equal(notificationCount + 1, await db.Outbox.CountAsync(o => o.ResourceId == work.Id &&
                    o.RecipientId == factory.ResidentId && o.Kind == "work_order.updated"));
                Assert.Equal(auditCount + 1, await db.Audit.CountAsync(a => a.ResourceId == work.Id &&
                    a.Outcome == "Success" && a.ActorId == managerId && a.Action.StartsWith("work_order.")));
                var audit = await db.Audit.Where(a => a.ResourceId == work.Id && a.Outcome == "Success" &&
                    a.ActorId == managerId && a.Action.StartsWith("work_order.")).OrderByDescending(a => a.At).FirstAsync();
                using var snapshot = JsonDocument.Parse(audit.ChangesJson);
                var change = Assert.Single(snapshot.RootElement.GetProperty("changes").EnumerateArray(),
                    entry => entry.GetProperty("entityType").GetString() == nameof(WorkOrder));
                Assert.Equal(from.ToString(), change.GetProperty("before").GetProperty("Status").GetString());
                Assert.Equal(target.ToString(), change.GetProperty("after").GetProperty("Status").GetString());
                if (target == WorkStatus.Resolved)
                {
                    Assert.InRange(saved.ResolvedAt!.Value, before, DateTimeOffset.UtcNow);
                    Assert.Equal(saved.ResolvedAt.Value.AddDays(7), saved.AutoCloseAt);
                }
                else
                {
                    Assert.Null(saved.AutoCloseAt);
                    Assert.Equal(target == WorkStatus.Closed ? resolvedAt : null, saved.ResolvedAt);
                }
            }
    }

    [Fact]
    public async Task ManagerOverridesRejectInvalidInputInvalidAssignmentsDuplicateStatusAndStaleWritesAtomically()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.Status = WorkStatus.OnHold;
        await db.SaveChangesAsync();
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var path = $"/api/v1/work-orders/{work.Id}";
        foreach (var body in new object[] {
            new { version = work.Version }, new { status = (string?)null, version = work.Version },
            new { status = "NotAStatus", version = work.Version }, new { status = 99, version = work.Version },
            new { status = "Closed", version = new byte[7] }, new { status = "Closed", version = new byte[9] },
            new { status = "Closed" } })
            await ReadProblemAsync(await manager.PostAsJsonAsync(path + "/transitions", body), HttpStatusCode.BadRequest);
        foreach (var body in new object[] {
            new { version = work.Version }, new { priority = (string?)null, version = work.Version },
            new { priority = "Unknown", version = work.Version }, new { priority = -1, version = work.Version } })
            await ReadProblemAsync(await manager.PutAsJsonAsync(path + "/priority", body), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await manager.PostAsJsonAsync(path + "/transitions",
            new { status = "OnHold", version = work.Version }), HttpStatusCode.Conflict);
        await ReadProblemAsync(await manager.PostAsJsonAsync(path + "/transitions",
            new { status = "Closed", version = new byte[8] }), HttpStatusCode.Conflict);
        await ReadProblemAsync(await manager.PostAsJsonAsync(path + "/transitions",
            new { status = "Assigned", version = work.Version }), HttpStatusCode.Conflict);
        work.TechnicianId = factory.ResidentId;
        await db.SaveChangesAsync();
        await ReadProblemAsync(await manager.PostAsJsonAsync(path + "/transitions",
            new { status = "Assigned", version = work.Version }), HttpStatusCode.BadRequest);
        work.TechnicianId = factory.TechnicianId;
        var technician = await db.Accounts.SingleAsync(a => a.Id == factory.TechnicianId);
        technician.Enabled = false;
        await db.SaveChangesAsync();
        await ReadProblemAsync(await manager.PostAsJsonAsync(path + "/transitions",
            new { status = "Assigned", version = work.Version }), HttpStatusCode.BadRequest);
        Assert.False(await db.History.AnyAsync(h => h.WorkOrderId == work.Id));
        Assert.False(await db.Outbox.AnyAsync(o => o.ResourceId == work.Id));

        technician.Enabled = true;
        await db.SaveChangesAsync();
        var staleVersion = work.Version;
        var saved = await Move(manager, work, "Closed");
        await ReadProblemAsync(await manager.PostAsJsonAsync(path + "/transitions",
            new { status = "Triaged", version = staleVersion }), HttpStatusCode.Conflict);
        await ReadProblemAsync(await manager.PutAsJsonAsync(path + "/priority",
            new { priority = "Urgent", version = staleVersion }), HttpStatusCode.Conflict);
        await db.Entry(work).ReloadAsync();
        Assert.Equal(WorkStatus.Closed, work.Status);
        Assert.Equal(Priority.Normal, work.Priority);
        Assert.Equal(saved.Version, work.Version);
        Assert.Single(await db.History.Where(h => h.WorkOrderId == work.Id).ToListAsync());
        Assert.Single(await db.Outbox.Where(o => o.ResourceId == work.Id).ToListAsync());
    }

    [Theory]
    [InlineData(WorkStatus.Resolved)]
    [InlineData(WorkStatus.Closed)]
    [InlineData(WorkStatus.Cancelled)]
    public async Task OnlyTheScopedBuildingManagerCanChangeTerminalPriorityWithoutRestartingResolution(WorkStatus status)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.Status = status;
        work.TechnicianId = factory.TechnicianId;
        work.ResolvedAt = status == WorkStatus.Cancelled ? null : DateTimeOffset.UtcNow.AddDays(-2);
        work.AutoCloseAt = status == WorkStatus.Resolved ? work.ResolvedAt!.Value.AddDays(7) : null;
        await db.SaveChangesAsync();
        var oldResolution = work.ResolvedAt;
        var path = $"/api/v1/work-orders/{work.Id}/priority";
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var body = new { priority = "Urgent", version = work.Version };
        await ReadProblemAsync(await admin.PutAsJsonAsync(path, body), HttpStatusCode.Conflict);
        await ReadProblemAsync(await outsider.PutAsJsonAsync(path, body), HttpStatusCode.NotFound);
        foreach (var denied in new[] { technician, resident })
            await ReadProblemAsync(await denied.PutAsJsonAsync(path, body), HttpStatusCode.Forbidden);
        using var manager = factory.Client(ApiFactory.ManagerOid);
        var response = await manager.PutAsJsonAsync(path, body);
        response.EnsureSuccessStatusCode();
        var saved = (await response.Content.ReadFromJsonAsync<WorkOrder>(Json))!;
        Assert.Equal(status, saved.Status);
        Assert.Equal(Priority.Urgent, saved.Priority);
        Assert.Equal(oldResolution, saved.ResolvedAt);
        Assert.Equal(status == WorkStatus.Resolved ? oldResolution!.Value.AddDays(7) : (DateTimeOffset?)null, saved.AutoCloseAt);
        Assert.NotEqual(Convert.ToBase64String(work.Version), Convert.ToBase64String(saved.Version));
        Assert.False(await db.History.AnyAsync(h => h.WorkOrderId == work.Id));
        await ReadProblemAsync(await manager.PutAsJsonAsync(path, body), HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ManagerRoleInAnotherBuildingDoesNotGrantAdministratorTechnicianOrResidentAnOverride()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.Status = WorkStatus.Closed;
        work.TechnicianId = factory.TechnicianId;
        var adminId = await db.Accounts.Where(a => a.ObjectId == ApiFactory.AdminOid).Select(a => a.Id).SingleAsync();
        db.Roles.Add(new RoleAssignment
        {
            UserAccountId = adminId,
            Role = Role.BuildingManager,
            BuildingId = factory.OtherBuildingId
        });
        await db.SaveChangesAsync();
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var technician = factory.Client(ApiFactory.TechnicianOid);
        using var resident = factory.Client(ApiFactory.ResidentOid);
        using var outsider = factory.Client(ApiFactory.OutsiderOid);
        foreach (var target in Enum.GetValues<WorkStatus>().Where(status => status != WorkStatus.Closed))
        {
            var body = new { status = target.ToString(), version = work.Version };
            foreach (var denied in new[] { admin, technician, resident })
            {
                var response = await denied.PostAsJsonAsync($"/api/v1/work-orders/{work.Id}/transitions", body);
                Assert.True(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Conflict);
            }
            await ReadProblemAsync(await outsider.PostAsJsonAsync($"/api/v1/work-orders/{work.Id}/transitions", body),
                HttpStatusCode.NotFound);
        }
        await db.Entry(work).ReloadAsync();
        Assert.Equal(WorkStatus.Closed, work.Status);
        Assert.False(await db.History.AnyAsync(h => h.WorkOrderId == work.Id));
        Assert.False(await db.Outbox.AnyAsync(o => o.ResourceId == work.Id));
    }

    private sealed class WorkOrderClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
