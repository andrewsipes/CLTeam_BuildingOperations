using BuildingOperations.Shared;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Theory]
    [InlineData("primary-key", 2627, "PK_Buildings")]
    [InlineData("required-name", 515, "Name")]
    [InlineData("missing-unit", 547, "FK_Leases_Units")]
    [InlineData("missing-household", 547, "FK_Leases_Households")]
    [InlineData("restricted-delete", 547, "REFERENCE")]
    [InlineData("floor-unique", 2601, "IX_Floors_BuildingId_Number")]
    [InlineData("global-role-unique", 2601, "IX_Roles_UserAccountId_Role_BuildingId")]
    [InlineData("role-scope", 547, "CK_Role_Scope")]
    [InlineData("floor-scope", 547, "FK_Units_Floors")]
    [InlineData("work-order-scope", 547, "FK_WorkOrders_Units")]
    [InlineData("meter-scope", 547, "FK_Meters_Units")]
    [InlineData("announcement-scope", 547, "FK_Announcements_Floors")]
    [InlineData("unit-area", 547, "CK_Unit_Area")]
    [InlineData("unit-width", 547, "CK_Unit_Area")]
    [InlineData("unit-height", 547, "CK_Unit_Area")]
    [InlineData("member-dates", 547, "CK_Member_Dates")]
    [InlineData("owner-dates", 547, "CK_Owner_Dates")]
    [InlineData("lease-dates", 547, "CK_Lease_Dates")]
    [InlineData("lease-rent", 547, "CK_Lease_Dates")]
    [InlineData("occupancy-dates", 547, "CK_Occupancy_Dates")]
    [InlineData("occupancy-unique", 2601, "IX_Occupancies_LeaseId")]
    [InlineData("sla-hours", 547, "CK_Sla_Hours")]
    [InlineData("sla-priority", 547, "CK_Sla_Priority")]
    [InlineData("configuration-kind", 547, "CK_Configuration_Kind")]
    [InlineData("work-status-low", 547, "CK_WorkOrder_Enums")]
    [InlineData("work-status-high", 547, "CK_WorkOrder_Enums")]
    [InlineData("work-priority-low", 547, "CK_WorkOrder_Enums")]
    [InlineData("work-priority-high", 547, "CK_WorkOrder_Enums")]
    [InlineData("history-status", 547, "CK_History_Status")]
    [InlineData("empty-attachment", 547, "CK_Attachment_Size")]
    [InlineData("oversized-attachment", 547, "CK_Attachment_Size")]
    [InlineData("lease-document-empty", 547, "CK_LeaseDocument_Size")]
    [InlineData("lease-document-oversized", 547, "CK_LeaseDocument_Size")]
    [InlineData("lease-document-duplicate", 2601, "IX_LeaseDocuments_LeaseId")]
    [InlineData("reading-negative", 547, "CK_Reading_Value")]
    [InlineData("reading-unique", 2601, "IX_Readings_MeterId_Date")]
    [InlineData("correction-value", 547, "CK_ReadingCorrection_Value")]
    [InlineData("correction-previous", 547, "CK_ReadingCorrection_Value")]
    [InlineData("correction-sequence", 547, "CK_ReadingCorrection_Value")]
    [InlineData("correction-reason", 547, "CK_ReadingCorrection_Value")]
    [InlineData("tariff-negative", 547, "CK_Tariff_Rate")]
    [InlineData("billing-dates", 547, "CK_Billing_Dates")]
    [InlineData("billing-cost", 547, "CK_Billing_Dates")]
    [InlineData("billing-due", 547, "CK_Billing_Dates")]
    [InlineData("billing-allocation", 547, "CK_Billing_Allocation")]
    [InlineData("payment-zero", 547, "CK_Payment_Amount")]
    [InlineData("payment-precision", 547, "CK_Payment_Amount")]
    [InlineData("announcement-dates", 547, "CK_Announcement_Dates")]
    [InlineData("announcement-role-low", 547, "CK_Announcement_Role")]
    [InlineData("announcement-role-high", 547, "CK_Announcement_Role")]
    [InlineData("notification-account", 547, "FK_Notifications_Accounts")]
    [InlineData("outbox-unique", 2601, "IX_Outbox_Key")]
    public async Task IntegrityConstraintsRejectInvalidRawWrites(string scenario, int errorNumber, string constraint)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var unit = await db.Units.SingleAsync(u => u.Id == factory.UnitId);
        var floor = await db.Floors.SingleAsync(f => f.Id == factory.FloorId);
        var lease = await db.Leases.SingleAsync(l => l.UnitId == unit.Id);
        var member = await db.Members.FirstAsync(m => m.HouseholdId == factory.HouseholdId);
        var adminId = await db.Accounts.Where(a => a.ObjectId == ApiFactory.AdminOid).Select(a => a.Id).SingleAsync();
        var from = new DateOnly(2035, 1, 1);
        var until = from.AddDays(1);
        var meter = new Meter { BuildingId = factory.BuildingId, SerialNumber = "Integrity", Utility = "water" };
        var reading = new MeterReading { MeterId = meter.Id, Date = from, Value = 0 };
        var run = new BillingRun { BuildingId = factory.BuildingId, From = from, Until = until, DueDate = until };
        var statement = new Statement { BillingRunId = run.Id, UnitId = unit.Id, HouseholdId = factory.HouseholdId };
        db.AddRange(meter, reading, run, statement);
        await db.SaveChangesAsync();
        var id = Guid.NewGuid();
        var missing = Guid.NewGuid();
        var at = DateTimeOffset.UtcNow;
        var expires = at.AddDays(1);

        FormattableString sql = scenario switch
        {
            "primary-key" => $"INSERT Buildings (Id, Name, Address) VALUES ({factory.BuildingId}, 'Duplicate', 'Synthetic')",
            "required-name" => $"INSERT Buildings (Id, Name, Address) VALUES ({id}, NULL, 'Synthetic')",
            "missing-unit" => $"INSERT Leases (Id, UnitId, HouseholdId, [From], Until, MonthlyRent, Cancelled) VALUES ({id}, {missing}, {factory.HouseholdId}, {from}, {until}, 0, 0)",
            "missing-household" => $"INSERT Leases (Id, UnitId, HouseholdId, [From], Until, MonthlyRent, Cancelled) VALUES ({id}, {unit.Id}, {missing}, {from}, {until}, 0, 0)",
            "restricted-delete" => $"DELETE Buildings WHERE Id = {factory.BuildingId}",
            "floor-unique" => $"INSERT Floors (Id, BuildingId, Number, Name) VALUES ({id}, {floor.BuildingId}, {floor.Number}, 'Duplicate')",
            "global-role-unique" => $"INSERT Roles (Id, UserAccountId, Role, BuildingId) VALUES ({id}, {adminId}, 0, NULL)",
            "role-scope" => $"INSERT Roles (Id, UserAccountId, Role, BuildingId) VALUES ({id}, {factory.ResidentId}, 2, NULL)",
            "floor-scope" => $"INSERT Units (Id, BuildingId, FloorId, Number, Area, X, Y, Width, Height, IsCommonSpace) VALUES ({id}, {factory.OtherBuildingId}, {floor.Id}, 'Wrong scope', 1, 0, 0, 1, 1, 0)",
            "work-order-scope" => $"UPDATE WorkOrders SET BuildingId = {factory.OtherBuildingId} WHERE Id = {factory.WorkOrderId}",
            "meter-scope" => $"INSERT Meters (Id, BuildingId, UnitId, SerialNumber, Utility) VALUES ({id}, {factory.OtherBuildingId}, {unit.Id}, 'Wrong scope', 'water')",
            "announcement-scope" => $"INSERT Announcements (Id, BuildingId, FloorId, Title, Body, PublishAt, ExpiresAt, Published, Expired) VALUES ({id}, {factory.OtherBuildingId}, {floor.Id}, 'Wrong scope', 'Synthetic', {at}, {expires}, 0, 0)",
            "unit-area" => $"UPDATE Units SET Area = 0 WHERE Id = {unit.Id}",
            "unit-width" => $"UPDATE Units SET Width = 0 WHERE Id = {unit.Id}",
            "unit-height" => $"UPDATE Units SET Height = 0 WHERE Id = {unit.Id}",
            "member-dates" => $"INSERT Members (Id, HouseholdId, PersonId, [From], Until) VALUES ({id}, {factory.HouseholdId}, {member.PersonId}, {from}, {from})",
            "owner-dates" => $"INSERT Ownerships (Id, UnitId, PersonId, [From], Until) VALUES ({id}, {unit.Id}, {member.PersonId}, {from}, {from})",
            "lease-dates" => $"INSERT Leases (Id, UnitId, HouseholdId, [From], Until, MonthlyRent, Cancelled) VALUES ({id}, {unit.Id}, {factory.HouseholdId}, {from}, {from}, 0, 0)",
            "lease-rent" => $"INSERT Leases (Id, UnitId, HouseholdId, [From], Until, MonthlyRent, Cancelled) VALUES ({id}, {unit.Id}, {factory.HouseholdId}, {from}, {until}, -0.0001, 0)",
            "occupancy-dates" => $"INSERT Occupancies (Id, LeaseId, [From], Until) VALUES ({id}, {lease.Id}, {from}, {from})",
            "occupancy-unique" => $"INSERT Occupancies (Id, LeaseId, [From]) VALUES ({id}, {lease.Id}, {from}), ({missing}, {lease.Id}, {until})",
            "sla-hours" => $"UPDATE SlaPolicies SET Hours = 0 WHERE Priority = 0",
            "sla-priority" => $"INSERT SlaPolicies (Id, Priority, Hours, AutoCloseHours) VALUES ({id}, 4, 1, 1)",
            "configuration-kind" => $"INSERT ConfigurationEntries (Id, Kind, Name, Enabled) VALUES ({id}, 2, 'Invalid kind', 1)",
            "work-status-low" => $"UPDATE WorkOrders SET Status = -1 WHERE Id = {factory.WorkOrderId}",
            "work-status-high" => $"UPDATE WorkOrders SET Status = 8 WHERE Id = {factory.WorkOrderId}",
            "work-priority-low" => $"UPDATE WorkOrders SET Priority = -1 WHERE Id = {factory.WorkOrderId}",
            "work-priority-high" => $"UPDATE WorkOrders SET Priority = 4 WHERE Id = {factory.WorkOrderId}",
            "history-status" => $"INSERT History (Id, WorkOrderId, Status, At) VALUES ({id}, {factory.WorkOrderId}, 8, {at})",
            "empty-attachment" => $"INSERT Attachments (Id, WorkOrderId, UploadedBy, ContentType, Content) VALUES ({id}, {factory.WorkOrderId}, {factory.ResidentId}, 'image/png', 0x)",
            "oversized-attachment" => $"INSERT Attachments (Id, WorkOrderId, UploadedBy, ContentType, Content) VALUES ({id}, {factory.WorkOrderId}, {factory.ResidentId}, 'image/png', {new byte[2097153]})",
            "lease-document-empty" => $"INSERT LeaseDocuments (Id, LeaseId, UploadedBy, UploadedAt, Content) VALUES ({id}, {lease.Id}, {adminId}, {at}, 0x)",
            "lease-document-oversized" => $"INSERT LeaseDocuments (Id, LeaseId, UploadedBy, UploadedAt, Content) VALUES ({id}, {lease.Id}, {adminId}, {at}, {new byte[2097153]})",
            "lease-document-duplicate" => $"INSERT LeaseDocuments (Id, LeaseId, UploadedBy, UploadedAt, Content) VALUES ({id}, {lease.Id}, {adminId}, {at}, 0x01), ({missing}, {lease.Id}, {adminId}, {at}, 0x01)",
            "reading-negative" => $"INSERT Readings (Id, MeterId, Date, Value) VALUES ({id}, {meter.Id}, {until}, -0.0001)",
            "reading-unique" => $"INSERT Readings (Id, MeterId, Date, Value) VALUES ({id}, {meter.Id}, {from}, 0)",
            "correction-value" => $"INSERT ReadingCorrections (Id, ReadingId, Sequence, PreviousValue, Value, Reason, At) VALUES ({id}, {reading.Id}, 1, 0, -0.0001, 'Synthetic', {at})",
            "correction-previous" => $"INSERT ReadingCorrections (Id, ReadingId, Sequence, PreviousValue, Value, Reason, At) VALUES ({id}, {reading.Id}, 1, -0.0001, 0, 'Synthetic', {at})",
            "correction-sequence" => $"INSERT ReadingCorrections (Id, ReadingId, Sequence, PreviousValue, Value, Reason, At) VALUES ({id}, {reading.Id}, 0, 0, 0, 'Synthetic', {at})",
            "correction-reason" => $"INSERT ReadingCorrections (Id, ReadingId, Sequence, PreviousValue, Value, Reason, At) VALUES ({id}, {reading.Id}, 1, 0, 0, '   ', {at})",
            "tariff-negative" => $"INSERT Tariffs (Id, BuildingId, Utility, EffectiveFrom, Rate) VALUES ({id}, {factory.BuildingId}, 'water', {from}, -0.0001)",
            "billing-dates" => $"INSERT BillingRuns (Id, BuildingId, [From], Until, SharedCost, Allocation, IssuedAt, DueDate) VALUES ({id}, {factory.BuildingId}, {until}, {from}, 0, 0, {at}, {until})",
            "billing-cost" => $"INSERT BillingRuns (Id, BuildingId, [From], Until, SharedCost, Allocation, IssuedAt, DueDate) VALUES ({id}, {factory.BuildingId}, {until}, {until.AddDays(1)}, -0.0001, 0, {at}, {until.AddDays(1)})",
            "billing-due" => $"INSERT BillingRuns (Id, BuildingId, [From], Until, SharedCost, Allocation, IssuedAt, DueDate) VALUES ({id}, {factory.BuildingId}, {until}, {until.AddDays(1)}, 0, 0, {at}, {until})",
            "billing-allocation" => $"INSERT BillingRuns (Id, BuildingId, [From], Until, SharedCost, Allocation, IssuedAt, DueDate) VALUES ({id}, {factory.BuildingId}, {until}, {until.AddDays(1)}, 0, 2, {at}, {until.AddDays(1)})",
            "payment-zero" => $"INSERT Payments (Id, StatementId, ActorId, IdempotencyKey, Amount, At) VALUES ({id}, {statement.Id}, {factory.ResidentId}, {missing}, 0, {at})",
            "payment-precision" => $"INSERT Payments (Id, StatementId, ActorId, IdempotencyKey, Amount, At) VALUES ({id}, {statement.Id}, {factory.ResidentId}, {missing}, 0.001, {at})",
            "announcement-dates" => $"INSERT Announcements (Id, BuildingId, Title, Body, PublishAt, ExpiresAt, Published, Expired) VALUES ({id}, {factory.BuildingId}, 'Invalid dates', 'Synthetic', {at}, {at}, 0, 0)",
            "announcement-role-low" => $"INSERT Announcements (Id, BuildingId, TargetRole, Title, Body, PublishAt, ExpiresAt, Published, Expired) VALUES ({id}, {factory.BuildingId}, -1, 'Invalid role', 'Synthetic', {at}, {expires}, 0, 0)",
            "announcement-role-high" => $"INSERT Announcements (Id, BuildingId, TargetRole, Title, Body, PublishAt, ExpiresAt, Published, Expired) VALUES ({id}, {factory.BuildingId}, 4, 'Invalid role', 'Synthetic', {at}, {expires}, 0, 0)",
            "notification-account" => $"INSERT Notifications (Id, UserAccountId, Kind, ResourceId, At, [Read]) VALUES ({id}, {missing}, 'Synthetic', {unit.Id}, {at}, 0)",
            "outbox-unique" => $"INSERT Outbox (Id, [Key], Kind, ResourceId, RecipientId, CreatedAt) VALUES ({id}, 'Integrity duplicate', 'Synthetic', {unit.Id}, {factory.ResidentId}, {at}), ({missing}, 'Integrity duplicate', 'Synthetic', {unit.Id}, {factory.ResidentId}, {at})",
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        var failure = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(sql));
        Assert.Equal(errorNumber, failure.Number);
        Assert.Contains(constraint, failure.Message);
    }

    [Fact]
    public async Task IntegrityAcceptsNullableTargetsAndValidDomainBoundaries()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var at = DateTimeOffset.UtcNow;
        db.AddRange(
            new Meter { BuildingId = factory.BuildingId, UnitId = null, SerialNumber = "Shared", Utility = "water" },
            new Meter { BuildingId = factory.BuildingId, UnitId = factory.UnitId, SerialNumber = "Unit", Utility = "water" },
            new Household { BuildingId = null, Name = "Legacy unscoped" },
            new Announcement { BuildingId = factory.BuildingId, FloorId = null, TargetRole = null, PublishAt = at, ExpiresAt = at.AddTicks(1) },
            new Announcement { BuildingId = factory.BuildingId, FloorId = factory.FloorId, TargetRole = Role.Administrator, PublishAt = at, ExpiresAt = at.AddDays(1) },
            new Announcement { BuildingId = factory.BuildingId, TargetRole = Role.Technician, PublishAt = at, ExpiresAt = at.AddDays(1) },
            new StatusHistory { WorkOrderId = factory.WorkOrderId, Status = WorkStatus.Submitted, At = at },
            new StatusHistory { WorkOrderId = factory.WorkOrderId, Status = WorkStatus.OnHold, At = at },
            new Tariff { BuildingId = factory.BuildingId, Utility = "water", EffectiveFrom = new DateOnly(2035, 1, 1), Rate = 0 });
        var work = await db.WorkOrders.SingleAsync(w => w.Id == factory.WorkOrderId);
        work.Status = WorkStatus.OnHold;
        work.Priority = Priority.Urgent;
        await db.SaveChangesAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        var untrusted = await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS [Value] FROM (
                SELECT is_disabled, is_not_trusted FROM sys.foreign_keys
                UNION ALL SELECT is_disabled, is_not_trusted FROM sys.check_constraints
            ) constraints WHERE is_disabled = 1 OR is_not_trusted = 1
            """).SingleAsync();
        Assert.Equal(0, untrusted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IntegrityMigrationValidatesExistingRowsAndRollsBackOnFailure(bool invalidExistingRow)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var migrator = db.GetService<IMigrator>();
        var migrations = db.Database.GetMigrations().ToArray();
        var integrity = Assert.Single(migrations, m => m.EndsWith("_IntegrityConstraints", StringComparison.Ordinal));
        await migrator.MigrateAsync(migrations.TakeWhile(m => m != integrity).Last());
        if (invalidExistingRow)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE WorkOrders SET BuildingId = {factory.OtherBuildingId} WHERE Id = {factory.WorkOrderId}");
            var failure = await Assert.ThrowsAsync<SqlException>(() => migrator.MigrateAsync(integrity));
            Assert.Equal(547, failure.Number);
            Assert.DoesNotContain(integrity, await db.Database.GetAppliedMigrationsAsync());
            Assert.Equal(0, await db.Database.SqlQuery<int>($"""
                SELECT COUNT(*) AS [Value] FROM sys.objects
                WHERE name IN ('AK_Units_Id_BuildingId', 'CK_WorkOrder_Enums', 'CK_Sla_Priority',
                    'CK_History_Status', 'CK_Configuration_Kind', 'CK_Billing_Allocation', 'CK_Announcement_Role')
                """).SingleAsync());
            Assert.Equal(factory.OtherBuildingId,
                await db.WorkOrders.Where(w => w.Id == factory.WorkOrderId).Select(w => w.BuildingId).SingleAsync());
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE WorkOrders SET BuildingId = {factory.BuildingId} WHERE Id = {factory.WorkOrderId}");
        }
        await migrator.MigrateAsync(integrity);
        Assert.Equal(integrity, (await db.Database.GetAppliedMigrationsAsync()).Last());
        Assert.Equal(factory.BuildingId,
            await db.WorkOrders.Where(w => w.Id == factory.WorkOrderId).Select(w => w.BuildingId).SingleAsync());
    }
}
