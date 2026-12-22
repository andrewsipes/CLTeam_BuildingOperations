using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace BuildingOperations.Tests;

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public static readonly Guid AdminOid = Guid.Parse("10000000-0000-0000-0000-000000000001");
    public static readonly Guid ResidentOid = Guid.Parse("10000000-0000-0000-0000-000000000002");
    public static readonly Guid TechnicianOid = Guid.Parse("10000000-0000-0000-0000-000000000003");
    public static readonly Guid ManagerOid = Guid.Parse("10000000-0000-0000-0000-000000000004");
    public static readonly Guid OutsiderOid = Guid.Parse("10000000-0000-0000-0000-000000000005");
    public Guid BuildingId { get; private set; }
    public Guid OtherBuildingId { get; private set; }
    public Guid UnitId { get; private set; }
    public Guid HouseholdId { get; private set; }
    public Guid ResidentId { get; private set; }
    public Guid TechnicianId { get; private set; }
    public Guid FloorId { get; private set; }
    public Guid WorkOrderId { get; private set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var connection = Environment.GetEnvironmentVariable("TEST_SQL_CONNECTION")
            ?? throw new InvalidOperationException("TEST_SQL_CONNECTION is required. Tests intentionally use real SQL Server.");
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Operations"] = connection,
            ["Jobs:Enabled"] = "false",
            ["Entra:TenantId"] = "20000000-0000-0000-0000-000000000001",
            ["Entra:Audience"] = "test-api",
            ["Logging:LogLevel:Default"] = "Warning",
            ["Logging:LogLevel:BuildingOperations.Shared.ReadCache"] = "Debug",
            ["Logging:LogLevel:Microsoft.EntityFrameworkCore"] = "Warning"
        }));
        builder.ConfigureServices(services =>
        {
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = "Test";
                options.DefaultChallengeScheme = "Test";
                options.DefaultForbidScheme = "Test";
            }).AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", _ => { });
        });
    }

    public HttpClient Client(Guid? oid = null)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        if (oid is { } id) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test", id.ToString());
        return client;
    }

    public async Task InitializeAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        await db.Database.MigrateAsync();
        await SeedData.SeedAsync(db);
        var building = await db.Buildings.OrderBy(b => b.Name).FirstAsync();
        BuildingId = building.Id;
        OtherBuildingId = await db.Buildings.Where(b => b.Id != BuildingId).Select(b => b.Id).FirstAsync();
        var unit = await db.Units.Where(u => u.BuildingId == BuildingId).OrderBy(u => u.Number).FirstAsync();
        UnitId = unit.Id;
        FloorId = unit.FloorId;
        var lease = await db.Leases.SingleAsync(l => l.UnitId == UnitId);
        HouseholdId = lease.HouseholdId;
        var member = await db.Members.SingleAsync(m => m.HouseholdId == HouseholdId);
        foreach (var (oid, role, buildingId) in new (Guid, Role, Guid?)[]
        {
            (AdminOid, Role.Administrator, null), (ResidentOid, Role.Resident, BuildingId),
            (TechnicianOid, Role.Technician, BuildingId), (ManagerOid, Role.BuildingManager, BuildingId),
            (OutsiderOid, Role.BuildingManager, OtherBuildingId)
        })
        {
            var person = oid == ResidentOid ? await db.People.SingleAsync(p => p.Id == member.PersonId) :
                new Person
                {
                    DisplayName = $"Synthetic {role}",
                    Email = $"synthetic-{role}@example.invalid",
                    Phone = SyntheticContacts.Phone
                };
            if (oid != ResidentOid) db.People.Add(person);
            var account = new UserAccount { ObjectId = oid, PersonId = person.Id };
            db.Accounts.Add(account);
            db.Roles.Add(new RoleAssignment { UserAccountId = account.Id, Role = role, BuildingId = buildingId });
            if (oid == ResidentOid) ResidentId = account.Id;
            if (oid == TechnicianOid) TechnicianId = account.Id;
        }
        await db.SaveChangesAsync();
        var work = new WorkOrder
        {
            BuildingId = BuildingId,
            UnitId = UnitId,
            ReportedBy = ResidentId,
            Title = "Synthetic leak",
            Description = "Synthetic maintenance request",
            CreatedAt = DateTimeOffset.UtcNow,
            DueAt = DateTimeOffset.UtcNow.AddDays(2)
        };
        db.WorkOrders.Add(work);
        WorkOrderId = work.Id;
        await db.SaveChangesAsync();
    }
}

public sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var value = Request.Headers.Authorization.ToString();
        if (!value.StartsWith("Test ", StringComparison.Ordinal) || !Guid.TryParse(value[5..], out var oid))
            return Task.FromResult(AuthenticateResult.NoResult());
        var identity = new ClaimsIdentity([new Claim("oid", oid.ToString())], Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}
