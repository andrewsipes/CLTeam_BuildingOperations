using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;

namespace BuildingOperations.Shared;

public static class SeedData
{
    public static async Task BootstrapAsync(OperationsDbContext db, IConfiguration config) =>
        _ = await BootstrapAdminAsync(db, config, ensureLocal: false);

    public static Task<bool> EnsureLocalAdminAsync(OperationsDbContext db, IConfiguration config, IHostEnvironment environment)
    {
        if (!environment.IsDevelopment() || config["Auth:Mode"] != "Local")
            throw new InvalidOperationException("Ensuring a local administrator requires Development and Local authentication.");
        return BootstrapAdminAsync(db, config, ensureLocal: true);
    }

    private static async Task<bool> BootstrapAdminAsync(OperationsDbContext db, IConfiguration config, bool ensureLocal)
    {
        var local = config["Auth:Mode"] == "Local";
        var oid = Guid.NewGuid();
        if (!local && (!Guid.TryParse(config["Bootstrap:AdminObjectId"], out oid) || oid == Guid.Empty))
            throw new InvalidOperationException("Bootstrap:AdminObjectId must be an Entra user object ID.");
        var password = config["LocalAdmin:Password"];
        var userName = config["LocalAdmin:UserName"] ?? "admin";
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var administrators = db.Roles.Where(r => r.Role == Role.Administrator);
        if (await administrators.AnyAsync())
        {
            if (!ensureLocal)
                throw new InvalidOperationException("An administrator already exists. Use the authorized accounts API.");
            if (!await db.LocalCredentials.AnyAsync(c =>
                db.Accounts.Any(a => a.Id == c.UserAccountId && a.Enabled) &&
                administrators.Any(r => r.UserAccountId == c.UserAccountId)))
                throw new InvalidOperationException("An administrator exists, but none has an enabled local account. No administrator was created or changed.");
            await tx.CommitAsync();
            return false;
        }
        if (local && (string.IsNullOrWhiteSpace(password) || password.Length < 12 || password.Length > 128 ||
            string.IsNullOrWhiteSpace(userName) || userName.Length > 64))
            throw new InvalidOperationException("Local bootstrap requires LocalAdmin:Password (12-128 characters) and a username of 1-64 characters.");
        var person = new Person { DisplayName = "Initial administrator" };
        person.Email = SyntheticContacts.Email(person.Id);
        person.Phone = SyntheticContacts.Phone;
        var account = new UserAccount { ObjectId = oid, PersonId = person.Id };
        db.People.Add(person);
        db.Accounts.Add(account);
        if (local)
        {
            var credential = new LocalCredential
            {
                UserAccountId = account.Id,
                UserName = userName.Trim(),
                NormalizedUserName = userName.Trim().ToUpperInvariant()
            };
            credential.PasswordHash = new PasswordHasher<LocalCredential>().HashPassword(credential, password!);
            db.LocalCredentials.Add(credential);
        }
        db.Roles.Add(new RoleAssignment { UserAccountId = account.Id, Role = Role.Administrator });
        db.Audit.Add(new AuditEntry { ActorId = account.Id, Action = "administrator.bootstrapped", ResourceId = account.Id, At = DateTimeOffset.UtcNow, CorrelationId = "bootstrap" });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }

    public static async Task SeedAsync(OperationsDbContext db)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        foreach (var priority in Enum.GetValues<Priority>())
            if (!await db.SlaPolicies.AnyAsync(p => p.Priority == priority))
                db.SlaPolicies.Add(new SlaPolicy
                {
                    Priority = priority,
                    Hours = priority switch
                    { Priority.Urgent => 4, Priority.High => 24, Priority.Normal => 72, _ => 168 }
                });
        if (!await db.Buildings.AnyAsync())
        {
            for (var b = 1; b <= 2; b++)
            {
                var building = new Building
                {
                    Name = $"Example Building {b}",
                    Address = $"{b} Example Lane",
                    Contact = $"Building {b} office - office{b}@example.invalid",
                    Status = BuildingStatus.Active
                };
                var floor = new Floor { BuildingId = building.Id, Number = 1, Name = "First floor" };
                db.Buildings.Add(building);
                db.Floors.Add(floor);
                for (var i = 1; i <= 3; i++)
                {
                    var unit = new Unit
                    {
                        BuildingId = building.Id,
                        FloorId = floor.Id,
                        Number = $"1{i:00}",
                        Type = UnitType.Apartment,
                        Rooms = i,
                        Area = 60 + i * 10,
                        X = (i - 1) * 100,
                        Y = 0,
                        Width = 90,
                        Height = 80
                    };
                    var household = new Household { Name = $"Synthetic household {b}-{i}" };
                    var person = new Person { DisplayName = $"Synthetic resident {b}-{i}" };
                    person.Email = SyntheticContacts.Email(person.Id);
                    person.Phone = SyntheticContacts.Phone;
                    var today = DateOnly.FromDateTime(DateTime.UtcNow);
                    db.Units.Add(unit);
                    db.Households.Add(household);
                    db.People.Add(person);
                    db.Members.Add(new HouseholdMember { HouseholdId = household.Id, PersonId = person.Id, From = today.AddYears(-1) });
                    db.Leases.Add(new Lease { UnitId = unit.Id, HouseholdId = household.Id, From = today.AddYears(-1), Until = today.AddYears(1), MonthlyRent = 1000 + i * 100 });
                }
            }
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }
}
