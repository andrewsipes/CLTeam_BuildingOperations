using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

public static class DashboardTestData
{
    public static readonly Guid BuildingId = Id(1);
    public static readonly Guid ComparisonBuildingId = Id(2);
    private static Guid Id(int value) => Guid.Parse($"52000000-0000-0000-0000-{value:x12}");

    public static async Task<bool> SeedAsync(OperationsDbContext db, IConfiguration configuration,
        IHostEnvironment environment, TimeProvider time)
    {
        if (!environment.IsDevelopment() || configuration["Auth:Mode"] != "Local")
            throw new InvalidOperationException("Dashboard test data requires Development and Local authentication.");
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var existing = await db.Buildings.CountAsync(b => b.Id == BuildingId || b.Id == ComparisonBuildingId);
        if (existing != 0)
        {
            if (existing != 2 || !await db.Audit.AnyAsync(a => a.ResourceId == BuildingId && a.Action == "dashboard_demo.seeded"))
                throw new InvalidOperationException("Reserved dashboard-demo buildings exist without a complete fixture marker.");
            await tx.CommitAsync();
            return false;
        }
        var accounts = new Dictionary<Role, UserAccount>();
        foreach (var role in Enum.GetValues<Role>())
        {
            var name = $"TEST{role.ToString().ToUpperInvariant()}";
            var account = await (from credential in db.LocalCredentials
                                 join user in db.Accounts on credential.UserAccountId equals user.Id
                                 where credential.NormalizedUserName == name && user.Enabled
                                 select user).SingleOrDefaultAsync();
            if (account is null || !await db.Roles.AnyAsync(r => r.UserAccountId == account.Id && r.Role == role))
                throw new InvalidOperationException($"An enabled test{role.ToString().ToLowerInvariant()} login with its matching role is required. Existing accounts and passwords are never reset.");
            accounts.Add(role, account);
        }
        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var month = new DateOnly(today.Year, today.Month, 1);
        db.Buildings.AddRange(
            new Building { Id = BuildingId, Name = "Dashboard Demo - Cedar Court", Address = "10 Synthetic Demo Lane" },
            new Building { Id = ComparisonBuildingId, Name = "Dashboard Demo - Maple House", Address = "20 Synthetic Demo Lane" });
        foreach (var (building, floorId) in new[] { (BuildingId, Id(10)), (ComparisonBuildingId, Id(11)) })
        {
            db.Floors.Add(new Floor { Id = floorId, BuildingId = building, Name = "Ground floor", Number = 0 });
            foreach (var role in new[] { Role.BuildingManager, Role.Technician })
                db.Roles.Add(new RoleAssignment { UserAccountId = accounts[role].Id, Role = role, BuildingId = building });
        }
        db.Roles.Add(new RoleAssignment { UserAccountId = accounts[Role.Resident].Id, Role = Role.Resident, BuildingId = BuildingId });
        var units = Enumerable.Range(0, 7).Select(index => new Unit
        {
            Id = Id(20 + index),
            BuildingId = index < 5 ? BuildingId : ComparisonBuildingId,
            FloorId = index < 5 ? Id(10) : Id(11),
            Number = index == 4 ? "Lobby" : $"{101 + (index < 5 ? index : index - 5)}",
            Area = index == 4 ? 40 : 80,
            IsCommonSpace = index == 4,
            X = (index < 5 ? index : index - 5) * 100,
            Width = 90,
            Height = 80
        }).ToArray();
        db.Units.AddRange(units);
        var households = new List<Household>();
        for (var index = 0; index < 4; index++)
        {
            var unit = units[index == 3 ? 5 : index];
            var personId = accounts[Role.Resident].PersonId;
            if (index != 0)
            {
                var person = new Person { DisplayName = $"Dashboard demo resident {index + 1}", BuildingId = unit.BuildingId };
                person.Email = SyntheticContacts.Email(person.Id);
                person.Phone = SyntheticContacts.Phone;
                db.People.Add(person);
                personId = person.Id;
            }
            var household = new Household { BuildingId = unit.BuildingId, Name = $"Dashboard demo household {index + 1}" };
            households.Add(household);
            var lease = new Lease
            {
                UnitId = unit.Id,
                HouseholdId = household.Id,
                From = month.AddYears(-1),
                Until = today.AddDays(new[] { 20, 45, 75, 120 }[index]),
                MonthlyRent = 1200
            };
            db.Households.Add(household);
            db.Members.Add(new HouseholdMember { PersonId = personId, HouseholdId = household.Id, From = lease.From });
            db.Leases.Add(lease);
            db.Occupancies.Add(new Occupancy { LeaseId = lease.Id, From = lease.From });
            db.Ownerships.Add(new UnitOwnership { PersonId = personId, UnitId = unit.Id, From = lease.From });
        }
        foreach (var (unit, index) in units.Take(3).Select((unit, index) => (unit, index)))
        {
            var meter = new Meter
            {
                BuildingId = BuildingId,
                UnitId = unit.Id,
                Utility = "water",
                SerialNumber = $"DASHBOARD-DEMO-{unit.Number}-WATER"
            };
            db.Meters.Add(meter);
            db.Readings.Add(new MeterReading { MeterId = meter.Id, Date = month.AddDays(-1), Value = 100 });
            if (index == 0) db.Readings.Add(new MeterReading { MeterId = meter.Id, Date = today, Value = 125 });
        }
        db.Tariffs.Add(new Tariff { BuildingId = BuildingId, Utility = "water", EffectiveFrom = month.AddYears(-1), Rate = 2 });
        var run = new BillingRun
        {
            BuildingId = BuildingId,
            From = month.AddMonths(-1),
            Until = month,
            DueDate = today.AddDays(10),
            IssuedAt = now.AddHours(-2),
            SharedCost = 150,
            Allocation = AllocationMethod.Equal
        };
        db.BillingRuns.Add(run);
        for (var index = 0; index < 3; index++)
        {
            var statement = new Statement { BillingRunId = run.Id, UnitId = units[index].Id, HouseholdId = households[index].Id, Total = 1250 };
            db.Statements.Add(statement);
            db.StatementLines.AddRange(
                new StatementLine { StatementId = statement.Id, Description = "Demo rent", Amount = 1200 },
                new StatementLine { StatementId = statement.Id, Description = "Demo shared costs", Amount = 50 });
            if (index != 1)
                db.Payments.Add(new SimulatedPayment
                {
                    StatementId = statement.Id,
                    ActorId = accounts[index == 0 ? Role.Resident : Role.BuildingManager].Id,
                    Amount = index == 0 ? 300 : 1250,
                    IdempotencyKey = Guid.NewGuid(),
                    At = now.AddHours(-1)
                });
        }
        var scenarios = new[]
        {
            (WorkStatus.Submitted, Priority.Low, 2, now.AddDays(5), "New cupboard repair"),
            (WorkStatus.Triaged, Priority.Normal, 10, now.AddDays(2), "Lobby lighting review"),
            (WorkStatus.Assigned, Priority.High, 3, now, "Tap inspection due today"),
            (WorkStatus.InProgress, Priority.Urgent, 40, now.AddDays(-3), "Overdue heating repair"),
            (WorkStatus.OnHold, Priority.Normal, 15, now.AddDays(3), "Door repair awaiting parts"),
            (WorkStatus.Resolved, Priority.Low, 5, now.AddDays(-1), "Repaired window awaiting confirmation"),
            (WorkStatus.Closed, Priority.Normal, 35, now.AddDays(-20), "Completed smoke alarm check"),
            (WorkStatus.Cancelled, Priority.High, 9, now.AddDays(-2), "Cancelled duplicate repair")
        };
        foreach (var (status, priority, age, due, title) in scenarios)
        {
            var assigned = status is not (WorkStatus.Submitted or WorkStatus.Triaged or WorkStatus.Cancelled);
            var work = new WorkOrder
            {
                BuildingId = BuildingId,
                UnitId = status == WorkStatus.Triaged ? units[4].Id : units[0].Id,
                ReportedBy = accounts[status == WorkStatus.Triaged ? Role.BuildingManager : Role.Resident].Id,
                TechnicianId = assigned ? accounts[Role.Technician].Id : null,
                Status = status,
                Priority = priority,
                Title = $"Demo: {title}",
                Description = "Synthetic dashboard scenario; not a real maintenance request.",
                CreatedAt = now.AddDays(-age),
                DueAt = due,
                SlaBreached = status is WorkStatus.Assigned or WorkStatus.InProgress,
                ResolvedAt = status is WorkStatus.Resolved or WorkStatus.Closed ? now.AddHours(-1) : null,
                AutoCloseAt = status == WorkStatus.Resolved ? now.AddDays(7) : null
            };
            db.WorkOrders.Add(work);
            db.History.Add(new StatusHistory { WorkOrderId = work.Id, Status = status, At = now, ActorId = accounts[Role.BuildingManager].Id });
            db.Audit.Add(new AuditEntry
            {
                ActorId = accounts[Role.Administrator].Id,
                BuildingId = BuildingId,
                ResourceId = work.Id,
                Action = "dashboard_demo.work_order_seeded",
                At = now,
                CorrelationId = "dashboard-demo"
            });
        }
        db.WorkOrders.Add(new WorkOrder
        {
            BuildingId = ComparisonBuildingId,
            UnitId = units[5].Id,
            ReportedBy = accounts[Role.BuildingManager].Id,
            TechnicianId = accounts[Role.Technician].Id,
            Title = "Demo: Maple House ventilation check",
            Description = "Synthetic comparison-building assignment.",
            Status = WorkStatus.Assigned,
            Priority = Priority.Normal,
            CreatedAt = now.AddDays(-1),
            DueAt = now.AddDays(4)
        });
        db.Announcements.AddRange(
            new Announcement
            {
                BuildingId = BuildingId,
                Title = "Demo: Welcome to Cedar Court",
                Body = "Synthetic building notice for dashboard testing.",
                PublishAt = now.AddHours(-2),
                ExpiresAt = now.AddDays(30),
                Published = true
            },
            new Announcement
            {
                BuildingId = BuildingId,
                TargetRole = Role.Resident,
                Title = "Demo: Resident water-meter reminder",
                Body = "Synthetic resident-only notice. Review this month's meter reading.",
                PublishAt = now.AddHours(-1),
                ExpiresAt = now.AddDays(30),
                Published = true
            },
            new Announcement
            {
                BuildingId = BuildingId,
                TargetRole = Role.Technician,
                Title = "Demo: Technician maintenance briefing",
                Body = "Synthetic staff-only notice; it must not appear on the resident dashboard.",
                PublishAt = now,
                ExpiresAt = now.AddDays(30),
                Published = true
            });
        foreach (var account in accounts.Values)
            db.Notifications.Add(new Notification { UserAccountId = account.Id, ResourceId = BuildingId, Kind = "dashboard_demo.ready", At = now });
        db.Audit.Add(new AuditEntry
        {
            ActorId = accounts[Role.Administrator].Id,
            BuildingId = BuildingId,
            ResourceId = BuildingId,
            EntityType = nameof(Building),
            Action = "dashboard_demo.seeded",
            ChangesJson = "{\"operation\":\"seed\",\"synthetic\":true}",
            CorrelationId = "dashboard-demo",
            At = now
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }
}
