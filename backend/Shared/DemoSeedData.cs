using System.Globalization;
using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

public static class DemoSeedData
{
    private const int SeedVersion = 3;
    public static Guid Id(int value) => Guid.Parse($"53000000-0000-0000-0000-{value:x12}");
    public static Guid AuroraId => Id(1);
    public static Guid ApartmentId => Id(1016);
    public static Guid AccountId(Role role) => Id(100 + (int)role);
    public static string UserName(Role role) => role switch
    {
        Role.Resident => "ana",
        Role.BuildingManager => "mihai",
        Role.Technician => "ioana",
        Role.Administrator => "radu",
        _ => throw new ArgumentOutOfRangeException(nameof(role))
    };

    public static async Task<bool> SeedAsync(OperationsDbContext db, IConfiguration config,
        IHostEnvironment environment, TimeProvider time)
    {
        if (!environment.IsDevelopment() || config["Auth:Mode"] != "Local")
            throw new InvalidOperationException("Demo seeding requires Development and Local authentication, including for Release images.");
        var password = DatabaseInitialization.ReadSecret(config, "Demo:Password");
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 12 or > 128)
            throw new InvalidOperationException("Supply Demo:Password with 12-128 characters from private configuration.");
        var seed = config.GetValue("Demo:RandomSeed", 42);
        var reference = config["Demo:ReferenceDate"] is { Length: > 0 } date
            ? DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture)
            : DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var month = new DateOnly(reference.Year, reference.Month, 1);
        var now = new DateTimeOffset(reference.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var markerText = $"{{\"version\":{SeedVersion},\"seed\":{seed},\"referenceDate\":\"{reference:yyyy-MM-dd}\"}}";
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var marker = await db.Audit.SingleOrDefaultAsync(a => a.ResourceId == AuroraId && a.Action == "demo.seeded");
        if (marker is not null)
        {
            using var json = System.Text.Json.JsonDocument.Parse(marker.ChangesJson);
            if (json.RootElement.GetProperty("version").GetInt32() != SeedVersion)
                throw new InvalidOperationException("The demo fixture uses an incompatible layout version. Use a new disposable database; existing demo progress is never reset.");
            if (json.RootElement.GetProperty("seed").GetInt32() != seed ||
                (config["Demo:ReferenceDate"] is { Length: > 0 } &&
                 json.RootElement.GetProperty("referenceDate").GetString() != reference.ToString("yyyy-MM-dd")))
                throw new InvalidOperationException("Demo seed settings differ from the existing fixture. Use a new disposable database; existing demo progress is never reset.");
            await tx.CommitAsync();
            return false;
        }
        if (await db.Buildings.AnyAsync(b => b.Id == AuroraId || b.Id == Id(2) ||
            b.Name == "Aurora Residence" || b.Name == "Cedar Residence"))
            throw new InvalidOperationException("Reserved demo buildings exist without a completed seed marker.");
        foreach (var role in Enum.GetValues<Role>())
        {
            var name = UserName(role).ToUpperInvariant();
            var accountId = AccountId(role);
            if (await db.LocalCredentials.AnyAsync(c => c.NormalizedUserName == name) ||
                await db.Accounts.AnyAsync(a => a.Id == accountId || a.ObjectId == accountId))
                throw new InvalidOperationException($"Reserved demo identity {UserName(role)} is already in use.");
        }
        var next = 10000;
        Guid NextId() => Id(next++);
        var random = new Random(seed);
        var hasher = new PasswordHasher<LocalCredential>();
        foreach (var role in Enum.GetValues<Role>())
        {
            var personId = role == Role.Resident ? Id(2032) : Id(200 + (int)role);
            if (role != Role.Resident)
                db.People.Add(new Person
                {
                    Id = personId,
                    Email = SyntheticContacts.Email(personId),
                    Phone = SyntheticContacts.Phone,
                    DisplayName = UserName(role) switch
                    { "mihai" => "Mihai", "ioana" => "Ioana", _ => "Radu" }
                });
            db.Accounts.Add(new UserAccount { Id = AccountId(role), ObjectId = AccountId(role), PersonId = personId });
            var credential = new LocalCredential
            {
                Id = NextId(),
                UserAccountId = AccountId(role),
                UserName = UserName(role),
                NormalizedUserName = UserName(role).ToUpperInvariant()
            };
            credential.PasswordHash = hasher.HashPassword(credential, password);
            db.LocalCredentials.Add(credential);
            foreach (var building in role == Role.Administrator ? new Guid?[] { null } :
                role == Role.Resident ? [AuroraId] : [AuroraId, Id(2)])
                db.Roles.Add(new RoleAssignment { Id = NextId(), UserAccountId = AccountId(role), Role = role, BuildingId = building });
        }
        var units = new List<Unit>();
        var households = new List<Household>();
        var rents = new List<decimal>();
        var consumption = new List<int>();
        for (var buildingIndex = 0; buildingIndex < 2; buildingIndex++)
        {
            var buildingId = Id(1 + buildingIndex);
            db.Buildings.Add(new Building
            {
                Id = buildingId,
                Name = buildingIndex == 0 ? "Aurora Residence" : "Cedar Residence",
                Address = $"{buildingIndex + 1} Synthetic Demo Lane",
                Contact = $"Synthetic management office - office{buildingIndex + 1}@example.invalid",
                Status = buildingIndex == 0 ? BuildingStatus.Active : BuildingStatus.Inactive
            });
            db.Tariffs.Add(new Tariff
            {
                Id = NextId(),
                BuildingId = buildingId,
                Utility = "water",
                EffectiveFrom = month.AddMonths(-14),
                Rate = 2
            });
            for (var floor = 1; floor <= 6; floor++)
                db.Floors.Add(new Floor
                {
                    Id = Id(10 + buildingIndex * 6 + floor),
                    BuildingId = buildingId,
                    Number = floor,
                    Name = $"Floor {floor}"
                });
            for (var index = 0; index < 30; index++)
            {
                var global = buildingIndex * 30 + index;
                var floor = index / 5 + 1;
                var slot = index % 5;
                var (x, y, width, height) = buildingIndex == 0
                    ? (slot * 100m, 0m, 90m, 80m)
                    : (slot % 3 * 140m, slot / 3 * 110m, 120m, 90m);
                var unit = new Unit
                {
                    Id = Id(1000 + global),
                    BuildingId = buildingId,
                    FloorId = Id(10 + buildingIndex * 6 + floor),
                    Number = $"{floor}{(char)('A' + index % 5)}",
                    Type = index switch { 27 => UnitType.Commercial, 28 => UnitType.Storage, 29 => UnitType.Parking, _ => UnitType.Apartment },
                    Rooms = index switch { 28 or 29 => 0, 27 => 1, _ => 1 + index % 4 },
                    Area = 60 + random.Next(0, 41),
                    X = x,
                    Y = y,
                    Width = width,
                    Height = height
                };
                var household = new Household
                {
                    Id = Id(3000 + global),
                    BuildingId = buildingId,
                    Name = global == 16 ? "Ana's synthetic household" : $"Synthetic household {global + 1:00}"
                };
                var rent = 1000 + random.Next(0, 41) * 10;
                var usage = random.Next(5, 16);
                units.Add(unit);
                households.Add(household);
                rents.Add(rent);
                consumption.Add(usage);
                db.Units.Add(unit);
                db.Households.Add(household);
                for (var member = 0; member < 2; member++)
                {
                    var personId = Id(2000 + global * 2 + member);
                    db.People.Add(new Person
                    {
                        Id = personId,
                        BuildingId = buildingId,
                        Email = SyntheticContacts.Email(personId),
                        Phone = SyntheticContacts.Phone,
                        DisplayName = personId == Id(2032) ? "Ana" : $"Synthetic resident {global * 2 + member + 1:000}"
                    });
                    db.Members.Add(new HouseholdMember
                    {
                        Id = NextId(),
                        HouseholdId = household.Id,
                        PersonId = personId,
                        From = month.AddYears(-2)
                    });
                }
                var lease = new Lease
                {
                    Id = NextId(),
                    UnitId = unit.Id,
                    HouseholdId = household.Id,
                    From = month.AddYears(-2),
                    Until = month.AddYears(2),
                    MonthlyRent = rent
                };
                db.Leases.Add(lease);
                db.Occupancies.Add(new Occupancy { Id = NextId(), LeaseId = lease.Id, From = lease.From });
                db.Ownerships.Add(new UnitOwnership
                {
                    Id = NextId(),
                    UnitId = unit.Id,
                    PersonId = Id(2000 + global * 2),
                    From = lease.From
                });
                if (global == 16)
                {
                    db.Ownerships.Add(new UnitOwnership
                    {
                        Id = Id(7001),
                        UnitId = unit.Id,
                        PersonId = Id(2000 + global * 2 + 1),
                        From = month.AddMonths(-6)
                    });
                    db.Ownerships.Add(new UnitOwnership
                    {
                        Id = Id(7002),
                        UnitId = unit.Id,
                        PersonId = Id(2000 + global * 2 + 1),
                        From = month.AddYears(-3),
                        Until = month.AddYears(-2)
                    });
                }
                if (global == 17)
                    db.Ownerships.Add(new UnitOwnership
                    {
                        Id = Id(7003),
                        UnitId = unit.Id,
                        PersonId = Id(2000 + global * 2 + 1),
                        From = month.AddMonths(1),
                        Until = month.AddYears(1)
                    });
                var meter = new Meter
                {
                    Id = Id(4000 + global),
                    BuildingId = buildingId,
                    UnitId = unit.Id,
                    Utility = "water",
                    SerialNumber = $"DEMO-{buildingIndex + 1}-{unit.Number}-WATER",
                    UnitOfMeasure = "m3",
                    InstalledOn = month.AddMonths(-14)
                };
                db.Meters.Add(meter);
                for (var boundary = -13; boundary <= 0; boundary++)
                    db.Readings.Add(new MeterReading
                    {
                        Id = NextId(),
                        MeterId = meter.Id,
                        Date = month.AddMonths(boundary),
                        PeriodFrom = month.AddMonths(boundary - 1),
                        PeriodUntil = month.AddMonths(boundary),
                        Value = 1000 + (boundary + 13) * usage
                    });
            }
            var basement = new Floor { Id = Id(30 + buildingIndex * 2), BuildingId = buildingId, Number = -1, Name = "Basement" };
            var roof = new Floor { Id = Id(31 + buildingIndex * 2), BuildingId = buildingId, Number = 7, Name = "Roof" };
            db.Floors.AddRange(basement, roof);
            foreach (var (index, label, floorId, area) in new (int, string, Guid, decimal)[]
            {
                (0, "Stairs", Id(11 + buildingIndex * 6), 25),
                (1, "Basement", basement.Id, 80),
                (2, "Elevator", Id(11 + buildingIndex * 6), 8),
                (3, "Roof", roof.Id, 120)
            })
            {
                var (x, y, width, height) = buildingIndex == 0
                    ? (index * 100m, 100m, 90m, 80m)
                    : index switch
                    {
                        0 => (420m, 0m, 90m, 80m),
                        1 => (20m, 20m, 300m, 160m),
                        2 => (280m, 110m, 90m, 80m),
                        3 => (20m, 20m, 400m, 140m),
                        _ => throw new InvalidOperationException("Unknown demo common area.")
                    };
                db.Units.Add(new Unit
                {
                    Id = Id(1100 + buildingIndex * 4 + index),
                    BuildingId = buildingId,
                    FloorId = floorId,
                    Number = label,
                    Area = area,
                    IsCommonSpace = true,
                    X = x,
                    Y = y,
                    Width = width,
                    Height = height
                });
            }
        }
        // Leave the most recent completed month unissued for the month-end replay.
        foreach (var buildingId in new[] { AuroraId, Id(2) })
        {
            for (var offset = -13; offset <= -2; offset++)
            {
                var run = new BillingRun
                {
                    Id = NextId(),
                    BuildingId = buildingId,
                    From = month.AddMonths(offset),
                    Until = month.AddMonths(offset + 1),
                    SharedCost = 300,
                    Allocation = AllocationMethod.Equal,
                    IssuedAt = new DateTimeOffset(month.AddMonths(offset + 1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                    DueDate = month.AddMonths(offset + 1).AddDays(30)
                };
                db.BillingRuns.Add(run);
                for (var i = 0; i < units.Count; i++)
                {
                    if (units[i].BuildingId != buildingId) continue;
                    var statement = new Statement
                    {
                        Id = NextId(),
                        BillingRunId = run.Id,
                        UnitId = units[i].Id,
                        HouseholdId = households[i].Id,
                        Total = rents[i] + consumption[i] * 2 + 10
                    };
                    db.Statements.Add(statement);
                    foreach (var (description, amount) in new (string, decimal)[]
                        { ("Rent", rents[i]), ("water", consumption[i] * 2), ("Shared costs", 10) })
                        db.StatementLines.Add(new StatementLine
                        {
                            Id = NextId(),
                            StatementId = statement.Id,
                            Description = description,
                            Amount = amount
                        });
                }
            }
        }
        var states = Enum.GetValues<WorkStatus>();
        for (var i = 0; i < 300; i++)
        {
            var status = states[i % states.Length];
            var unit = i == 0 ? units[16] : units[random.Next(units.Count)];
            var assigned = status is WorkStatus.Assigned or WorkStatus.InProgress or WorkStatus.OnHold or WorkStatus.Resolved or WorkStatus.Closed;
            var work = new WorkOrder
            {
                Id = Id(5000 + i),
                BuildingId = unit.BuildingId,
                UnitId = unit.Id,
                ReportedBy = unit.Id == ApartmentId ? AccountId(Role.Resident) : AccountId(Role.BuildingManager),
                TechnicianId = assigned ? AccountId(Role.Technician) : null,
                Title = i == 0 ? "Apartment leak - Aurora 4B" : $"Synthetic repair {i:000}",
                Description = i == 0 ? "Synthetic kitchen pipe leak for Ana, Mihai, and Ioana to replay." : "Synthetic demonstration request.",
                Status = status,
                Priority = (Priority)(i % 4),
                CreatedAt = now.AddDays(-1 - i),
                DueAt = now.AddDays(7),
                ResolvedAt = status is WorkStatus.Resolved or WorkStatus.Closed ? now.AddHours(-2) : null,
                AutoCloseAt = status == WorkStatus.Resolved ? now.AddDays(7) : null
            };
            db.WorkOrders.Add(work);
            db.History.Add(new StatusHistory
            {
                Id = NextId(),
                WorkOrderId = work.Id,
                Status = status,
                ActorId = AccountId(Role.BuildingManager),
                At = work.CreatedAt
            });
        }
        db.Audit.Add(new AuditEntry
        {
            Id = NextId(),
            ActorId = AccountId(Role.Administrator),
            BuildingId = AuroraId,
            ResourceId = AuroraId,
            Action = "demo.seeded",
            EntityType = nameof(Building),
            At = now,
            CorrelationId = $"demo-seed-v{SeedVersion}",
            ChangesJson = markerText
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }
}
