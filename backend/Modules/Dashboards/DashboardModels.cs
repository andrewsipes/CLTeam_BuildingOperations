namespace BuildingOperations.Modules.Dashboards;

public sealed record CountByLabel(string Label, int Count);
public sealed record HomeSnapshot(Guid Id, string Number, string Floor, decimal Area);
public sealed record StatementSnapshot(Guid Id, string Unit, DateOnly From, DateOnly Until,
    DateOnly DueDate, DateTimeOffset IssuedAt, decimal Total, decimal Paid, decimal Balance);
public sealed record MeterSnapshot(Guid Id, string SerialNumber, string Utility, DateOnly? ReadingDate, decimal? Value);
public sealed record MeteringSnapshot(DateOnly PeriodStart, int ActiveMeters, int MissingReadings,
    IReadOnlyList<MeterSnapshot> Meters);
public sealed record ResidentDashboard(IReadOnlyList<HomeSnapshot> Units, StatementSnapshot? LatestStatement,
    decimal OutstandingBalance, MeteringSnapshot Metering);
public sealed record PropertySnapshot(string Name, int Floors, int ResidentialUnits, int SharedSpaces,
    int LeasedUnits, int People, int CurrentOwners);
public sealed record WorkloadSnapshot(int Open, int Unassigned, int SlaBreaches,
    int UpToSevenDays, int EightToThirtyDays, int OverThirtyDays,
    IReadOnlyList<CountByLabel> ByStatus, IReadOnlyList<CountByLabel> ByPriority);
public sealed record BillingPeriodSnapshot(Guid Id, DateOnly From, DateOnly Until, DateOnly DueDate,
    DateTimeOffset IssuedAt, decimal SharedCost);
public sealed record FinanceSnapshot(decimal OutstandingBalance, int Statements,
    IReadOnlyList<BillingPeriodSnapshot> RecentRuns);
public sealed record LeaseSnapshot(Guid Id, string Unit, string Household, DateOnly Until);
public sealed record LeaseExpirySnapshot(int Within30Days, int Within60Days, int Within90Days,
    IReadOnlyList<LeaseSnapshot> Upcoming);
public sealed record TariffSnapshot(string Utility, DateOnly EffectiveFrom, decimal Rate);
public sealed record ManagerDashboard(PropertySnapshot Property, WorkloadSnapshot Workload,
    FinanceSnapshot Finance, MeteringSnapshot Metering, LeaseExpirySnapshot Leases,
    IReadOnlyList<TariffSnapshot> Tariffs);
public sealed record BuildingSnapshot(Guid Id, string Name, int Floors, int Units, int OpenWorkOrders);
public sealed record SlaSnapshot(string Priority, int Hours, int AutoCloseHours);
public sealed record ConfigurationSnapshot(int Categories, int UtilityTypes, IReadOnlyList<SlaSnapshot> Sla);
public sealed record PlatformDashboard(int Accounts, int EnabledAccounts, int DisabledAccounts,
    int AccountsWithoutRoles, IReadOnlyList<CountByLabel> UsersByRole, int BuildingCount,
    IReadOnlyList<BuildingSnapshot> Buildings, ConfigurationSnapshot Configuration,
    Shared.JobHealthSnapshot Jobs, int PendingNotifications);
