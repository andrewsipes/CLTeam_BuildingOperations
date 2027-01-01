using System.Net;
using System.Net.Http.Json;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task M705CsvExportUsesStoredBuildingRolesAndAuditsSuccessfulDownloads()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var otherUnit = await db.Units.Where(u => u.BuildingId == factory.OtherBuildingId).Select(u => u.Id).FirstAsync();
        var other = new WorkOrder
        {
            BuildingId = factory.OtherBuildingId,
            UnitId = otherUnit,
            ReportedBy = factory.ResidentId,
            Title = "Synthetic other-building CSV row",
            Description = "Synthetic export isolation",
            CreatedAt = DateTimeOffset.UtcNow,
            DueAt = DateTimeOffset.UtcNow.AddDays(1)
        };
        db.WorkOrders.Add(other);
        await db.SaveChangesAsync();
        var path = $"/api/v1/buildings/{factory.BuildingId}/work-orders.csv";
        foreach (var identity in new[] { ApiFactory.ManagerOid, ApiFactory.AdminOid })
        {
            using var client = factory.Client(identity);
            using var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Equal("work-orders.csv", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
            var csv = await response.Content.ReadAsStringAsync();
            Assert.StartsWith("Id,Title,Status,Priority,CreatedAt\r\n", csv);
            Assert.Contains(factory.WorkOrderId.ToString(), csv);
            Assert.DoesNotContain(other.Id.ToString(), csv);
            var correlation = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
            var audit = await db.Audit.SingleAsync(a => a.Action == "work_orders.exported" && a.CorrelationId == correlation);
            var actor = await db.Accounts.Where(a => a.ObjectId == identity).Select(a => a.Id).SingleAsync();
            Assert.Equal(actor, audit.ActorId);
            Assert.Equal(factory.BuildingId, audit.BuildingId);
            Assert.Equal(factory.BuildingId, audit.ResourceId);
            Assert.Equal(nameof(Building), audit.EntityType);
            Assert.Equal("Success", audit.Outcome);
            Assert.Equal("{\"operation\":\"export\",\"dataChanged\":false}", audit.ChangesJson);
        }
        var successfulExports = await db.Audit.CountAsync(a => a.Action == "work_orders.exported");
        foreach (var identity in new[] { ApiFactory.ResidentOid, ApiFactory.TechnicianOid, ApiFactory.OutsiderOid })
        {
            using var denied = factory.Client(identity);
            using var response = await denied.GetAsync(path);
            var problem = await ReadProblemAsync(response, HttpStatusCode.Forbidden);
            Assert.Equal("urn:building-operations:problem:forbidden", problem.GetProperty("type").GetString());
            Assert.DoesNotContain(other.Title, problem.ToString());
        }
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var crossBuilding = await manager.GetAsync($"/api/v1/buildings/{factory.OtherBuildingId}/work-orders.csv");
        var crossProblem = await ReadProblemAsync(crossBuilding, HttpStatusCode.Forbidden);
        Assert.Equal("urn:building-operations:problem:forbidden", crossProblem.GetProperty("type").GetString());
        using var anonymous = factory.Client();
        using var unauthenticated = await anonymous.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        var managerAccount = await db.Accounts.SingleAsync(a => a.ObjectId == ApiFactory.ManagerOid);
        managerAccount.Enabled = false;
        await db.SaveChangesAsync();
        using var disabled = await manager.GetAsync(path);
        var disabledProblem = await ReadProblemAsync(disabled, HttpStatusCode.Forbidden);
        Assert.Equal("urn:building-operations:problem:forbidden", disabledProblem.GetProperty("type").GetString());
        Assert.Equal(successfulExports, await db.Audit.CountAsync(a => a.Action == "work_orders.exported"));
    }

    [Fact]
    public async Task M705CsvMissingBuildingReturnsNotFoundAfterAuthorizationWithoutAnExportAudit()
    {
        var missing = Guid.NewGuid();
        var path = $"/api/v1/buildings/{missing}/work-orders.csv";
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var response = await admin.GetAsync(path);
        var problem = await ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("urn:building-operations:problem:not_found", problem.GetProperty("type").GetString());
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var denied = await manager.GetAsync(path);
        var deniedProblem = await ReadProblemAsync(denied, HttpStatusCode.Forbidden);
        Assert.Equal("urn:building-operations:problem:forbidden", deniedProblem.GetProperty("type").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.False(await db.Audit.AnyAsync(a => a.Action == "work_orders.exported" && a.BuildingId == missing));
    }

    [Fact]
    public async Task M705CsvEmptyBuildingReturnsOnlyTheHeaderAndRecordsTheDownload()
    {
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var created = await admin.PostAsJsonAsync("/api/v1/buildings",
            new { name = "Synthetic empty CSV building", address = "Example" });
        var id = (await ReadCreatedAsync(created, "/api/v1/buildings")).GetProperty("id").GetGuid();
        using var response = await admin.GetAsync($"/api/v1/buildings/{id}/work-orders.csv");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Id,Title,Status,Priority,CreatedAt\r\n", await response.Content.ReadAsStringAsync());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.True(await db.Audit.AnyAsync(a => a.Action == "work_orders.exported" && a.BuildingId == id));
    }

    [Theory]
    [InlineData(10000)]
    [InlineData(10001)]
    public async Task M705CsvEnforcesTheExactRowLimitWithoutTruncation(int count)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var existing = await db.WorkOrders.CountAsync(w => w.BuildingId == factory.BuildingId);
        var now = DateTimeOffset.UtcNow;
        db.WorkOrders.AddRange(Enumerable.Range(0, count - existing).Select(_ => new WorkOrder
        {
            BuildingId = factory.BuildingId,
            UnitId = factory.UnitId,
            ReportedBy = factory.ResidentId,
            Title = "Synthetic CSV limit row",
            Description = "Synthetic export boundary",
            CreatedAt = now,
            DueAt = now.AddDays(1)
        }));
        await db.SaveChangesAsync();
        Assert.Equal(count, await db.WorkOrders.CountAsync(w => w.BuildingId == factory.BuildingId));
        using var manager = factory.Client(ApiFactory.ManagerOid);
        using var response = await manager.GetAsync($"/api/v1/buildings/{factory.BuildingId}/work-orders.csv");
        if (count == 10000)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var rows = (await response.Content.ReadAsStringAsync()).Split("\r\n");
            Assert.Equal(count + 1, rows.Length);
            Assert.Equal("Id,Title,Status,Priority,CreatedAt", rows[0]);
            Assert.Equal(count, rows.Skip(1).Select(row => Guid.Parse(row.Split(',')[0])).Distinct().Count());
            Assert.Equal(1, await db.Audit.CountAsync(a => a.Action == "work_orders.exported"));
        }
        else
        {
            var problem = await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity);
            Assert.Equal("urn:building-operations:problem:export_too_large", problem.GetProperty("type").GetString());
            Assert.False(await db.Audit.AnyAsync(a => a.Action == "work_orders.exported"));
        }
    }
}
