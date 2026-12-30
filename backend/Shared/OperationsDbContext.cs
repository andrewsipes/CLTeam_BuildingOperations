using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

public sealed class OperationsDbContext(DbContextOptions<OperationsDbContext> options) : DbContext(options)
{
    public DbSet<Person> People => Set<Person>();
    public DbSet<UserAccount> Accounts => Set<UserAccount>();
    public DbSet<DashboardPreference> DashboardPreferences => Set<DashboardPreference>();
    public DbSet<LocalCredential> LocalCredentials => Set<LocalCredential>();
    public DbSet<UserSession> Sessions => Set<UserSession>();
    public DbSet<RoleAssignment> Roles => Set<RoleAssignment>();
    public DbSet<Building> Buildings => Set<Building>();
    public DbSet<Floor> Floors => Set<Floor>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<LayoutFeature> LayoutFeatures => Set<LayoutFeature>();
    public DbSet<Household> Households => Set<Household>();
    public DbSet<HouseholdMember> Members => Set<HouseholdMember>();
    public DbSet<UnitOwnership> Ownerships => Set<UnitOwnership>();
    public DbSet<Lease> Leases => Set<Lease>();
    public DbSet<LeaseDocument> LeaseDocuments => Set<LeaseDocument>();
    public DbSet<LeaseDraft> LeaseDrafts => Set<LeaseDraft>();
    public DbSet<Occupancy> Occupancies => Set<Occupancy>();
    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();
    public DbSet<ConfigurationEntry> ConfigurationEntries => Set<ConfigurationEntry>();
    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();
    public DbSet<StatusHistory> History => Set<StatusHistory>();
    public DbSet<WorkComment> Comments => Set<WorkComment>();
    public DbSet<InternalNote> Notes => Set<InternalNote>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<Meter> Meters => Set<Meter>();
    public DbSet<MeterReading> Readings => Set<MeterReading>();
    public DbSet<MeterReadingCorrection> ReadingCorrections => Set<MeterReadingCorrection>();
    public DbSet<Tariff> Tariffs => Set<Tariff>();
    public DbSet<BillingRun> BillingRuns => Set<BillingRun>();
    public DbSet<Statement> Statements => Set<Statement>();
    public DbSet<StatementLine> StatementLines => Set<StatementLine>();
    public DbSet<StatementAdjustment> StatementAdjustments => Set<StatementAdjustment>();
    public DbSet<SimulatedPayment> Payments => Set<SimulatedPayment>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AuditEntry> Audit => Set<AuditEntry>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        foreach (var type in b.Model.GetEntityTypes())
        {
            foreach (var p in type.GetProperties().Where(p => p.ClrType == typeof(decimal)))
            {
                p.SetPrecision(18);
                p.SetScale(4);
            }
        }
        b.Entity<Person>().HasOne<Building>().WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Person>().ToTable(t => t.HasCheckConstraint("CK_Person_Contact",
            "LEN(LTRIM(RTRIM([Email]))) > 0 AND LEN(LTRIM(RTRIM([Phone]))) > 0"));
        b.Entity<UserAccount>().HasIndex(x => x.ObjectId).IsUnique();
        b.Entity<DashboardPreference>().HasOne<UserAccount>().WithMany()
            .HasForeignKey(x => x.UserAccountId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LocalCredential>().HasIndex(x => x.NormalizedUserName).IsUnique();
        b.Entity<LocalCredential>().HasIndex(x => x.UserAccountId).IsUnique();
        b.Entity<LocalCredential>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserAccountId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<UserAccount>().HasIndex(x => x.PersonId).IsUnique();
        b.Entity<UserSession>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserAccountId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<UserSession>().HasIndex(x => new { x.UserAccountId, x.RevokedAt });
        b.Entity<UserAccount>().HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RoleAssignment>().HasIndex(x => new { x.UserAccountId, x.Role, x.BuildingId })
            .IsUnique().HasFilter(null);
        b.Entity<RoleAssignment>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserAccountId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RoleAssignment>().HasOne<Building>().WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RoleAssignment>().ToTable(t => t.HasCheckConstraint("CK_Role_Scope",
            "([Role] = 0 AND [BuildingId] IS NULL) OR ([Role] BETWEEN 1 AND 3 AND [BuildingId] IS NOT NULL)"));
        b.Entity<Floor>().HasIndex(x => new { x.BuildingId, x.Number }).IsUnique();
        b.Entity<Floor>().HasAlternateKey(x => new { x.Id, x.BuildingId });
        b.Entity<Floor>().HasOne<Building>().WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Unit>().HasOne<Floor>().WithMany().HasForeignKey(x => new { x.FloorId, x.BuildingId })
            .HasPrincipalKey(x => new { x.Id, x.BuildingId }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Unit>().HasAlternateKey(x => new { x.Id, x.BuildingId });
        b.Entity<LayoutFeature>().HasOne<Floor>().WithMany().HasForeignKey(x => new { x.FloorId, x.BuildingId })
            .HasPrincipalKey(x => new { x.Id, x.BuildingId }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LayoutFeature>().ToTable(t =>
        {
            t.HasCheckConstraint("CK_LayoutFeature_Kind", "[Kind] IN (0, 1, 3, 4)");
            t.HasCheckConstraint("CK_LayoutFeature_FixedSize", "[Kind] NOT IN (0, 1) OR ([Width] = 90 AND [Height] = 80)");
            t.HasCheckConstraint("CK_LayoutFeature_Geometry",
                "[X] BETWEEN 0 AND 1000000 AND [Y] BETWEEN 0 AND 1000000 AND " +
                "[Width] > 0 AND [Width] <= 1000000 AND [Height] > 0 AND [Height] <= 1000000 AND [QuarterTurns] BETWEEN 0 AND 3");
            t.HasCheckConstraint("CK_LayoutFeature_Label", "LEN(LTRIM(RTRIM([Label]))) > 0");
        });
        b.Entity<Unit>().HasIndex(x => new { x.BuildingId, x.Number }).IsUnique();
        b.Entity<Unit>().ToTable(t => t.HasCheckConstraint("CK_Unit_Area", "[Area] > 0 AND [Width] > 0 AND [Height] > 0"));
        b.Entity<Unit>().ToTable(t => t.HasCheckConstraint("CK_Unit_Type", "[Type] IS NULL OR [Type] BETWEEN 0 AND 3"));
        b.Entity<Unit>().ToTable(t => t.HasCheckConstraint("CK_Unit_Rooms", "[Rooms] IS NULL OR [Rooms] BETWEEN 0 AND 1000"));
        b.Entity<Unit>().ToTable(t => t.HasCheckConstraint("CK_Unit_UnavailableReason",
            "[UnavailableReason] IS NULL OR LEN(LTRIM(RTRIM([UnavailableReason]))) > 0"));
        b.Entity<Building>().Property(x => x.Status).HasConversion<string>().HasMaxLength(40)
            .HasDefaultValue(BuildingStatus.Active);
        b.Entity<Building>().Property(x => x.PaymentDueDays).HasDefaultValue(30);
        b.Entity<Building>().ToTable(t => t.HasCheckConstraint("CK_Building_PaymentDueDays", "[PaymentDueDays] >= 0"));
        b.Entity<Building>().ToTable(t => t.HasCheckConstraint("CK_Building_Status",
            "([Status] COLLATE Latin1_General_100_BIN2 = N'Active' AND DATALENGTH([Status]) = 12) OR " +
            "([Status] COLLATE Latin1_General_100_BIN2 = N'Inactive' AND DATALENGTH([Status]) = 16)"));
        b.Entity<Household>().HasOne<Building>().WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<HouseholdMember>().HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<HouseholdMember>().HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<HouseholdMember>().ToTable(t => t.HasCheckConstraint("CK_Member_Dates", "[Until] IS NULL OR [Until] > [From]"));
        b.Entity<UnitOwnership>().HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<UnitOwnership>().HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<UnitOwnership>().ToTable(t => t.HasCheckConstraint("CK_Owner_Dates", "[Until] IS NULL OR [Until] > [From]"));
        b.Entity<Lease>().HasIndex(x => new { x.UnitId, x.From, x.Until });
        b.Entity<Lease>().HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Lease>().HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Lease>().HasOne<Lease>().WithMany().HasForeignKey(x => x.PreviousLeaseId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Lease>().ToTable(t => t.HasCheckConstraint("CK_Lease_Dates", "[Until] > [From] AND [MonthlyRent] >= 0"));
        const string leaseTermsCheck = "([Currency] IS NULL OR (DATALENGTH([Currency]) = 6 AND " +
            "[Currency] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z][A-Z]')) " +
            "AND ([Deposit] IS NULL OR ([Currency] IS NOT NULL AND [Deposit] >= 0 AND [Deposit] <= 100000000))";
        b.Entity<Lease>().Property(l => l.Deposit).HasPrecision(18, 4);
        b.Entity<Lease>().ToTable(t => t.HasCheckConstraint("CK_Lease_Terms", leaseTermsCheck));
        b.Entity<Lease>().ToTable(t => t.HasCheckConstraint("CK_Lease_Termination",
            "([OriginalUntil] IS NULL AND [TerminationReason] IS NULL) OR " +
            "([OriginalUntil] IS NOT NULL AND [OriginalUntil] > [Until] AND [Cancelled] = 0 " +
            "AND [TerminationReason] IS NOT NULL AND LEN(LTRIM(RTRIM([TerminationReason]))) > 0)"));
        b.Entity<Lease>().ToTable(t => t.HasCheckConstraint("CK_Lease_Ended",
            "[EndedAt] IS NULL OR ([Cancelled] = 0 AND [OriginalUntil] IS NULL " +
            "AND DATEPART(TZOFFSET, [EndedAt]) = 0 AND CONVERT(date, [EndedAt]) >= [Until])"));
        b.Entity<Lease>().HasIndex(l => new { l.Until, l.Id })
            .HasFilter("[EndedAt] IS NULL AND [Cancelled] = 0 AND [OriginalUntil] IS NULL");
        b.Entity<LeaseDocument>().HasOne<Lease>().WithMany().HasForeignKey(d => d.LeaseId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LeaseDocument>().HasOne<UserAccount>().WithMany().HasForeignKey(d => d.UploadedBy).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LeaseDocument>().HasIndex(d => d.LeaseId).IsUnique();
        b.Entity<LeaseDocument>().ToTable(t =>
        {
            t.HasCheckConstraint("CK_LeaseDocument_Size", "DATALENGTH([Content]) BETWEEN 1 AND 2097152");
            t.UseSqlOutputClause(false);
        });
        b.Entity<LeaseDraft>().HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LeaseDraft>().HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LeaseDraft>().HasOne<Lease>().WithMany().HasForeignKey(x => x.PreviousLeaseId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LeaseDraft>().ToTable(t => t.HasCheckConstraint("CK_LeaseDraft_Dates", "[Until] > [From] AND [MonthlyRent] >= 0"));
        b.Entity<LeaseDraft>().Property(l => l.Deposit).HasPrecision(18, 4);
        b.Entity<LeaseDraft>().ToTable(t => t.HasCheckConstraint("CK_LeaseDraft_Terms", leaseTermsCheck));
        b.Entity<Occupancy>().HasOne<Lease>().WithMany().HasForeignKey(x => x.LeaseId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Occupancy>().HasIndex(x => x.LeaseId).IsUnique();
        b.Entity<Occupancy>().ToTable(t => t.HasCheckConstraint("CK_Occupancy_Dates", "[Until] IS NULL OR [Until] > [From]"));
        b.Entity<SlaPolicy>().HasIndex(x => x.Priority).IsUnique();
        b.Entity<SlaPolicy>().ToTable(t => t.HasCheckConstraint("CK_Sla_Hours", "[Hours] > 0 AND [AutoCloseHours] > 0"));
        b.Entity<SlaPolicy>().ToTable(t => t.HasCheckConstraint("CK_Sla_Priority", "[Priority] BETWEEN 0 AND 3"));
        b.Entity<SlaPolicy>().HasData(
            new SlaPolicy { Id = Guid.Parse("30000000-0000-0000-0000-000000000001"), Priority = Priority.Low, Hours = 168 },
            new SlaPolicy { Id = Guid.Parse("30000000-0000-0000-0000-000000000002"), Priority = Priority.Normal, Hours = 72 },
            new SlaPolicy { Id = Guid.Parse("30000000-0000-0000-0000-000000000003"), Priority = Priority.High, Hours = 24 },
            new SlaPolicy { Id = Guid.Parse("30000000-0000-0000-0000-000000000004"), Priority = Priority.Urgent, Hours = 4 });
        b.Entity<WorkOrder>().HasIndex(x => new { x.BuildingId, x.Status, x.CreatedAt });
        b.Entity<ConfigurationEntry>().HasIndex(x => new { x.Kind, x.Name }).IsUnique();
        b.Entity<ConfigurationEntry>().ToTable(t => t.HasCheckConstraint("CK_Configuration_Kind", "[Kind] BETWEEN 0 AND 1"));
        b.Entity<ConfigurationEntry>().HasData(
            new ConfigurationEntry { Id = Guid.Parse("40000000-0000-0000-0000-000000000001"), Kind = ConfigurationKind.UtilityType, Name = "water" },
            new ConfigurationEntry { Id = Guid.Parse("40000000-0000-0000-0000-000000000002"), Kind = ConfigurationKind.UtilityType, Name = "electricity" },
            new ConfigurationEntry { Id = Guid.Parse("40000000-0000-0000-0000-000000000003"), Kind = ConfigurationKind.UtilityType, Name = "gas" },
            new ConfigurationEntry { Id = Guid.Parse("40000000-0000-0000-0000-000000000004"), Kind = ConfigurationKind.Category, Name = "general" },
            new ConfigurationEntry { Id = Guid.Parse("40000000-0000-0000-0000-000000000005"), Kind = ConfigurationKind.UtilityType, Name = "cold-water" },
            new ConfigurationEntry { Id = Guid.Parse("40000000-0000-0000-0000-000000000006"), Kind = ConfigurationKind.UtilityType, Name = "hot-water" },
            new ConfigurationEntry { Id = Guid.Parse("40000000-0000-0000-0000-000000000007"), Kind = ConfigurationKind.UtilityType, Name = "heating" });
        b.Entity<WorkOrder>().HasOne<ConfigurationEntry>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<WorkOrder>().HasOne<Unit>().WithMany().HasForeignKey(x => new { x.UnitId, x.BuildingId })
            .HasPrincipalKey(x => new { x.Id, x.BuildingId }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<WorkOrder>().ToTable(t => t.HasCheckConstraint("CK_WorkOrder_Enums",
            "[Status] BETWEEN 0 AND 7 AND [Priority] BETWEEN 0 AND 3"));
        b.Entity<WorkOrder>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.ReportedBy).OnDelete(DeleteBehavior.Restrict);
        b.Entity<WorkOrder>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StatusHistory>().HasOne<WorkOrder>().WithMany().HasForeignKey(x => x.WorkOrderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StatusHistory>().ToTable(t => t.HasCheckConstraint("CK_History_Status", "[Status] BETWEEN 0 AND 7"));
        b.Entity<WorkComment>().HasOne<WorkOrder>().WithMany().HasForeignKey(x => x.WorkOrderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InternalNote>().HasOne<WorkOrder>().WithMany().HasForeignKey(x => x.WorkOrderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Attachment>().HasOne<WorkOrder>().WithMany().HasForeignKey(x => x.WorkOrderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Attachment>().ToTable(t => t.HasCheckConstraint("CK_Attachment_Size", "DATALENGTH([Content]) BETWEEN 1 AND 2097152"));
        b.Entity<Meter>().HasOne<Building>().WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Meter>().HasOne<Unit>().WithMany().HasForeignKey(x => new { x.UnitId, x.BuildingId })
            .HasPrincipalKey(x => new { x.Id, x.BuildingId }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Meter>().HasIndex(x => x.SerialNumber).IsUnique();
        b.Entity<Meter>().ToTable(t => t.HasCheckConstraint("CK_Meter_Details",
            "([UnitOfMeasure] IS NULL AND [InstalledOn] IS NULL) OR " +
            "([UnitOfMeasure] IS NOT NULL AND LEN(LTRIM(RTRIM([UnitOfMeasure]))) > 0 " +
            "AND [InstalledOn] IS NOT NULL AND ([RetiredOn] IS NULL OR [RetiredOn] >= [InstalledOn]))"));
        b.Entity<MeterReading>().HasOne<Meter>().WithMany().HasForeignKey(x => x.MeterId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MeterReading>().HasIndex(x => new { x.MeterId, x.Date }).IsUnique();
        b.Entity<MeterReading>().HasIndex(x => new { x.MeterId, x.PeriodFrom, x.PeriodUntil }).IsUnique()
            .HasFilter("[PeriodFrom] IS NOT NULL AND [PeriodUntil] IS NOT NULL");
        b.Entity<MeterReading>().ToTable(t => t.HasCheckConstraint("CK_Reading_Period",
            "([PeriodFrom] IS NULL AND [PeriodUntil] IS NULL) OR " +
            "([PeriodFrom] IS NOT NULL AND [PeriodUntil] IS NOT NULL AND [PeriodFrom] < [Date] " +
            "AND [Date] <= [PeriodUntil] AND DATEDIFF(day, [PeriodFrom], [PeriodUntil]) BETWEEN 1 AND 366)"));
        b.Entity<MeterReading>().ToTable(t => t.HasCheckConstraint("CK_Reading_Value", "[Value] >= 0"));
        b.Entity<MeterReading>().ToTable(t => t.HasCheckConstraint("CK_Reading_Photo",
            "([Photo] IS NULL AND [PhotoContentType] IS NULL) OR " +
            "([Photo] IS NOT NULL AND DATALENGTH([Photo]) BETWEEN 1 AND 2097152 " +
            "AND [PhotoContentType] IS NOT NULL AND [PhotoContentType] IN ('image/png', 'image/jpeg'))"));
        b.Entity<MeterReadingCorrection>().HasOne<MeterReading>().WithMany()
            .HasForeignKey(x => x.ReadingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MeterReadingCorrection>().HasIndex(x => new { x.ReadingId, x.Sequence }).IsUnique();
        b.Entity<MeterReadingCorrection>().ToTable(t =>
        {
            t.UseSqlOutputClause(false);
            t.HasCheckConstraint("CK_ReadingCorrection_Value", "[Value] >= 0 AND [PreviousValue] >= 0 AND [Sequence] > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0");
        });
        b.Entity<Tariff>().HasOne<Building>().WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Tariff>().HasIndex(x => new { x.BuildingId, x.Utility, x.EffectiveFrom }).IsUnique();
        b.Entity<Tariff>().ToTable(t => t.HasCheckConstraint("CK_Tariff_Rate", "[Rate] >= 0"));
        b.Entity<BillingRun>().HasOne<Building>().WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<BillingRun>().HasIndex(x => new { x.BuildingId, x.From, x.Until }).IsUnique();
        b.Entity<BillingRun>().ToTable(t => t.HasCheckConstraint("CK_Billing_Dates", "[Until] > [From] AND [SharedCost] >= 0 AND [DueDate] >= [Until]"));
        b.Entity<BillingRun>().ToTable(t => t.HasCheckConstraint("CK_Billing_Allocation", "[Allocation] BETWEEN 0 AND 1"));
        b.Entity<Statement>().HasOne<BillingRun>().WithMany().HasForeignKey(x => x.BillingRunId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Statement>().HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Statement>().HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Statement>().HasIndex(x => new { x.BillingRunId, x.UnitId }).IsUnique();
        b.Entity<StatementLine>().HasOne<Statement>().WithMany().HasForeignKey(x => x.StatementId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StatementAdjustment>().HasOne<Statement>().WithMany().HasForeignKey(x => x.StatementId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StatementAdjustment>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StatementAdjustment>().HasIndex(x => new { x.ActorId, x.IdempotencyKey }).IsUnique();
        b.Entity<StatementAdjustment>().ToTable(t =>
        {
            t.UseSqlOutputClause(false);
            t.HasCheckConstraint("CK_Adjustment_Details",
                "[Amount] <> 0 AND [Amount] = ROUND([Amount], 2) AND LEN(LTRIM(RTRIM([Reason]))) > 0");
        });
        b.Entity<SimulatedPayment>().HasOne<Statement>().WithMany().HasForeignKey(x => x.StatementId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<SimulatedPayment>().HasIndex(x => new { x.ActorId, x.IdempotencyKey }).IsUnique();
        b.Entity<SimulatedPayment>().ToTable(t => t.HasCheckConstraint("CK_Payment_Amount", "[Amount] > 0 AND [Amount] = ROUND([Amount], 2)"));
        b.Entity<SimulatedPayment>().ToTable(t => t.HasCheckConstraint("CK_Payment_Metadata",
            "([PaymentDate] IS NULL AND [Method] IS NULL AND [Reference] IS NULL) OR " +
            "([PaymentDate] IS NOT NULL AND [Method] IS NOT NULL AND LEN(LTRIM(RTRIM([Method]))) > 0 " +
            "AND [Reference] IS NOT NULL AND LEN(LTRIM(RTRIM([Reference]))) > 0)"));
        b.Entity<Announcement>().HasOne<Building>().WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Announcement>().HasOne<Floor>().WithMany().HasForeignKey(x => new { x.FloorId, x.BuildingId })
            .HasPrincipalKey(x => new { x.Id, x.BuildingId }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Announcement>().ToTable(t => t.HasCheckConstraint("CK_Announcement_Dates", "[ExpiresAt] > [PublishAt]"));
        b.Entity<Announcement>().ToTable(t => t.HasCheckConstraint("CK_Announcement_Role", "[TargetRole] IS NULL OR [TargetRole] BETWEEN 0 AND 3"));
        b.Entity<Notification>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserAccountId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Notification>().HasIndex(x => new { x.UserAccountId, x.At, x.Id })
            .IsDescending(false, true, false)
            .IncludeProperties(x => new { x.Kind, x.ResourceId, x.Read, x.Version });
        b.Entity<OutboxMessage>().HasIndex(x => x.Key).IsUnique();
        b.Entity<OutboxMessage>().HasIndex(x => new { x.CreatedAt, x.Id })
            .HasFilter("[DeliveredAt] IS NULL")
            .IncludeProperties(x => new { x.Key, x.Kind, x.ResourceId, x.RecipientId, x.DeliveredAt, x.Version });
        b.Entity<AuditEntry>().HasIndex(x => new { x.BuildingId, x.At });
        b.Entity<AuditEntry>().ToTable(t => t.UseSqlOutputClause(false));
        b.Entity<StatusHistory>().ToTable(t => t.UseSqlOutputClause(false));
        b.Entity<MeterReading>().ToTable(t => t.UseSqlOutputClause(false));
        b.Entity<Tariff>().ToTable(t => t.UseSqlOutputClause(false));
        b.Entity<Statement>().ToTable(t => t.UseSqlOutputClause(false));
        b.Entity<StatementLine>().ToTable(t => t.UseSqlOutputClause(false));
        b.Entity<SimulatedPayment>().ToTable(t => t.UseSqlOutputClause(false));
        b.Entity<BillingRun>().ToTable(t => t.UseSqlOutputClause(false));
        b.Entity<RoleAssignment>().ToTable(t => t.UseSqlOutputClause(false));
        b.Entity<Lease>().ToTable(t => t.UseSqlOutputClause(false));
        b.Entity<WorkOrder>().ToTable(t => t.UseSqlOutputClause(false));
        b.Entity<Announcement>().ToTable(t => t.UseSqlOutputClause(false));
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => SaveChangesAsync(true, cancellationToken);

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        PrepareChanges();
        await Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await DatabaseAuditContext.SetAsync(this, cancellationToken);
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        finally
        {
            try { await DatabaseAuditContext.ClearAsync(this); }
            finally { await Database.CloseConnectionAsync(); }
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        PrepareChanges();
        Database.OpenConnection();
        try
        {
            DatabaseAuditContext.Set(this);
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }
        finally
        {
            try { DatabaseAuditContext.Clear(this); }
            finally { Database.CloseConnection(); }
        }
    }

    private void PrepareChanges()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is AuditEntry or StatusHistory or MeterReading or MeterReadingCorrection or Tariff or StatementLine or StatementAdjustment or SimulatedPayment or BillingRun or LeaseDocument &&
                entry.State is EntityState.Modified or EntityState.Deleted)
                throw DomainException.Conflict("immutable_record", "Historical and issued records cannot be changed.");
            if (entry.Entity is Statement && entry.State == EntityState.Modified &&
                entry.Properties.Any(p => p.IsModified && p.Metadata.Name != nameof(Statement.Overdue)))
                throw DomainException.Conflict("immutable_statement", "Issued statement amounts and ownership cannot be changed.");
        }
        AuditCapture.Enrich(this);
    }
}
