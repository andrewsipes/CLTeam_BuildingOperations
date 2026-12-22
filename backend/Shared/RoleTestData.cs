using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

public static class RoleTestData
{
    public static readonly Guid BuildingId = Id(1);
    public static Guid AccountId(Role role) => Id(20 + (int)role);
    private static Guid Id(int value) => Guid.Parse($"51000000-0000-0000-0000-{value:x12}");

    public static async Task SeedAsync(OperationsDbContext db, IConfiguration configuration,
        IHostEnvironment environment, TimeProvider time)
    {
        if (!environment.IsDevelopment() || configuration["Auth:Mode"] != "Local")
            throw new InvalidOperationException("Role test accounts require Development and Local authentication.");
        var password = configuration["RoleTests:Password"];
        if (string.IsNullOrEmpty(password) || password.Length is < 8 or > 128)
            throw new InvalidOperationException("Supply RoleTests:Password with 8-128 characters explicitly.");
        var hasher = new PasswordHasher<LocalCredential>();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var exists = await db.Buildings.AnyAsync(b => b.Id == BuildingId);
        if (exists && !await db.Audit.AnyAsync(a => a.ResourceId == BuildingId && a.Action == "role_tests.seeded"))
            throw new InvalidOperationException("The reserved role-test building already exists without its fixture marker.");
        foreach (var role in Enum.GetValues<Role>())
        {
            var userName = $"test{role.ToString().ToLowerInvariant()}";
            var accountId = AccountId(role);
            var credential = await db.LocalCredentials.SingleOrDefaultAsync(c => c.NormalizedUserName == userName.ToUpperInvariant());
            if (exists)
            {
                if (credential is null || credential.UserAccountId != accountId ||
                    hasher.VerifyHashedPassword(credential, credential.PasswordHash, password) == PasswordVerificationResult.Failed ||
                    !await db.Accounts.AnyAsync(a => a.Id == accountId && a.Enabled) ||
                    await db.Roles.CountAsync(r => r.UserAccountId == accountId) != 1 ||
                    !await db.Roles.AnyAsync(r => r.UserAccountId == accountId && r.Role == role &&
                        r.BuildingId == (role == Role.Administrator ? (Guid?)null : BuildingId)))
                    throw new InvalidOperationException($"Role-test account {userName} was changed; refusing to reset it.");
                continue;
            }
            if (credential is not null || await db.Accounts.AnyAsync(a => a.Id == accountId || a.ObjectId == Id(100 + (int)role)))
                throw new InvalidOperationException($"The reserved role-test identity {userName} is already in use.");
            var person = new Person
            {
                Id = Id(10 + (int)role),
                BuildingId = role == Role.Resident ? BuildingId : null,
                DisplayName = $"Test {role}",
                Email = SyntheticContacts.Email(Id(10 + (int)role)),
                Phone = SyntheticContacts.Phone
            };
            db.People.Add(person);
            db.Accounts.Add(new UserAccount { Id = accountId, PersonId = person.Id, ObjectId = Id(100 + (int)role) });
            credential = new LocalCredential { UserAccountId = accountId, UserName = userName, NormalizedUserName = userName.ToUpperInvariant() };
            credential.PasswordHash = hasher.HashPassword(credential, password);
            db.LocalCredentials.Add(credential);
            db.Roles.Add(new RoleAssignment
            {
                UserAccountId = accountId,
                Role = role,
                BuildingId = role == Role.Administrator ? null : BuildingId
            });
        }
        if (exists)
        {
            await tx.CommitAsync();
            return;
        }
        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var month = new DateOnly(today.Year, today.Month, 1);
        db.Buildings.AddRange(
            new Building { Id = BuildingId, Name = "Role Test Building", Address = "1 Synthetic Test Lane" },
            new Building { Id = Id(2), Name = "Role Test Restricted Building", Address = "2 Synthetic Test Lane" });
        db.Floors.AddRange(
            new Floor { Id = Id(3), BuildingId = BuildingId, Name = "First floor", Number = 1 },
            new Floor { Id = Id(4), BuildingId = Id(2), Name = "Restricted floor", Number = 1 });
        var units = new[]
        {
            new Unit { Id = Id(50), BuildingId = BuildingId, FloorId = Id(3), Number = "101", Area = 70, X = 0, Width = 90, Height = 80 },
            new Unit { Id = Id(51), BuildingId = BuildingId, FloorId = Id(3), Number = "102", Area = 70, X = 100, Width = 90, Height = 80 },
            new Unit { Id = Id(52), BuildingId = BuildingId, FloorId = Id(3), Number = "Lobby", Area = 40, Y = 90, Width = 190, Height = 50, IsCommonSpace = true }
        };
        db.Units.AddRange(units);
        var otherPerson = new Person { DisplayName = "Test resident awaiting invitation", BuildingId = BuildingId };
        otherPerson.Email = SyntheticContacts.Email(otherPerson.Id);
        otherPerson.Phone = SyntheticContacts.Phone;
        db.People.Add(otherPerson);
        var households = new List<Household>();
        for (var index = 0; index < 2; index++)
        {
            var household = new Household { BuildingId = BuildingId, Name = $"Role test household {index + 1}" };
            households.Add(household);
            var personId = index == 0 ? Id(10 + (int)Role.Resident) : otherPerson.Id;
            var lease = new Lease
            {
                UnitId = units[index].Id,
                HouseholdId = household.Id,
                From = month.AddYears(-1),
                Until = index == 0 ? month.AddYears(1) : today.AddDays(14),
                MonthlyRent = 1100
            };
            db.Households.Add(household);
            db.Members.Add(new HouseholdMember { PersonId = personId, HouseholdId = household.Id, From = lease.From });
            db.Leases.Add(lease);
            db.Occupancies.Add(new Occupancy { LeaseId = lease.Id, From = lease.From });
            db.Ownerships.Add(new UnitOwnership { UnitId = units[index].Id, PersonId = personId, From = lease.From });
        }
        var meter = new Meter { BuildingId = BuildingId, UnitId = units[0].Id, SerialNumber = "ROLE-TEST-101-WATER", Utility = "water" };
        var sharedMeter = new Meter { BuildingId = BuildingId, SerialNumber = "ROLE-TEST-SHARED-WATER", Utility = "water" };
        db.Meters.AddRange(meter, sharedMeter);
        db.Tariffs.Add(new Tariff { BuildingId = BuildingId, Utility = "water", EffectiveFrom = month.AddYears(-1), Rate = 2 });
        for (var index = 0; index < 3; index++)
        {
            db.Readings.Add(new MeterReading { MeterId = meter.Id, Date = month.AddMonths(index - 2), Value = 100 + index * 10 });
            db.Readings.Add(new MeterReading { MeterId = sharedMeter.Id, Date = month.AddMonths(index - 2), Value = 200 + index * 10 });
        }
        var run = new BillingRun
        {
            BuildingId = BuildingId,
            From = month.AddMonths(-2),
            Until = month.AddMonths(-1),
            SharedCost = 100,
            Allocation = AllocationMethod.Equal,
            DueDate = month.AddDays(-1),
            IssuedAt = now.AddDays(-2)
        };
        db.BillingRuns.Add(run);
        for (var index = 0; index < 2; index++)
        {
            var statement = new Statement
            {
                BillingRunId = run.Id,
                UnitId = units[index].Id,
                HouseholdId = households[index].Id,
                Total = index == 0 ? 1180 : 1160
            };
            db.Statements.Add(statement);
            db.StatementLines.AddRange(
                new StatementLine { StatementId = statement.Id, Description = "Rent", Amount = 1100 },
                new StatementLine { StatementId = statement.Id, Description = "Shared costs", Amount = 50 },
                new StatementLine { StatementId = statement.Id, Description = "Shared water", Amount = 10 });
            if (index == 0)
                db.StatementLines.Add(new StatementLine { StatementId = statement.Id, Description = "water", Amount = 20 });
        }
        foreach (var status in new[] { WorkStatus.Submitted, WorkStatus.Triaged, WorkStatus.Assigned,
            WorkStatus.InProgress, WorkStatus.OnHold, WorkStatus.Resolved })
        {
            var assigned = status is not (WorkStatus.Submitted or WorkStatus.Triaged);
            var work = new WorkOrder
            {
                BuildingId = BuildingId,
                UnitId = units[0].Id,
                ReportedBy = AccountId(Role.Resident),
                TechnicianId = assigned ? AccountId(Role.Technician) : null,
                Status = status,
                Title = $"Role test: {status}",
                Description = "Synthetic repair for testing role-specific actions.",
                CreatedAt = now.AddDays(-4),
                DueAt = now.AddHours(-2),
                ResolvedAt = status == WorkStatus.Resolved ? now.AddMinutes(-5) : null,
                AutoCloseAt = status == WorkStatus.Resolved ? now.AddDays(3) : null
            };
            db.WorkOrders.Add(work);
            db.History.Add(new StatusHistory
            {
                WorkOrderId = work.Id,
                Status = status,
                ActorId = AccountId(assigned ? Role.Technician : Role.BuildingManager),
                At = now.AddMinutes(-5)
            });
            db.Comments.Add(new WorkComment
            {
                WorkOrderId = work.Id,
                AuthorId = AccountId(Role.BuildingManager),
                Text = "Resident-visible test comment.",
                At = now
            });
            db.Notes.Add(new InternalNote
            {
                WorkOrderId = work.Id,
                AuthorId = AccountId(Role.BuildingManager),
                Text = "Private test note: residents must never see this.",
                At = now
            });
        }
        foreach (var role in Enum.GetValues<Role>())
        {
            db.Notifications.Add(new Notification
            {
                UserAccountId = AccountId(role),
                ResourceId = BuildingId,
                Kind = "role_test.ready",
                At = now
            });
            db.Announcements.Add(new Announcement
            {
                BuildingId = BuildingId,
                FloorId = role == Role.Technician ? Id(3) : null,
                TargetRole = role,
                Title = $"Role test: {role} notice",
                Body = "Synthetic role-targeted announcement.",
                PublishAt = now.AddMinutes(-1),
                ExpiresAt = now.AddDays(30)
            });
        }
        db.Audit.Add(new AuditEntry
        {
            ActorId = AccountId(Role.Administrator),
            BuildingId = BuildingId,
            ResourceId = BuildingId,
            EntityType = nameof(Building),
            Action = "role_tests.seeded",
            ChangesJson = "{\"operation\":\"seed\",\"synthetic\":true}",
            CorrelationId = "role-test-seed",
            At = now
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }
}
