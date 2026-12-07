export interface CountByLabel { label: string; count: number }
export interface MeteringSnapshot {
  periodStart: string; activeMeters: number; missingReadings: number;
  meters: { id: string; serialNumber: string; utility: string; readingDate: string | null; value: number | null }[];
}
export interface ResidentDashboard {
  units: { id: string; number: string; floor: string; area: number }[];
  latestStatement: {
    id: string; unit: string; from: string; until: string; dueDate: string; issuedAt: string;
    total: number; paid: number; balance: number;
  } | null;
  outstandingBalance: number; metering: MeteringSnapshot;
}
export interface ManagerDashboard {
  property: { name: string; floors: number; residentialUnits: number; sharedSpaces: number;
    leasedUnits: number; people: number; currentOwners: number };
  workload: { open: number; unassigned: number; slaBreaches: number; upToSevenDays: number;
    eightToThirtyDays: number; overThirtyDays: number; byStatus: CountByLabel[]; byPriority: CountByLabel[] };
  finance: { outstandingBalance: number; statements: number;
    recentRuns: { id: string; from: string; until: string; dueDate: string; issuedAt: string; sharedCost: number }[] };
  metering: MeteringSnapshot;
  leases: { within30Days: number; within60Days: number; within90Days: number;
    upcoming: { id: string; unit: string; household: string; until: string }[] };
  tariffs: { utility: string; effectiveFrom: string; rate: number }[];
}
export interface PlatformDashboard {
  accounts: number; enabledAccounts: number; disabledAccounts: number; accountsWithoutRoles: number;
  usersByRole: CountByLabel[]; buildingCount: number;
  buildings: { id: string; name: string; floors: number; units: number; openWorkOrders: number }[];
  configuration: { categories: number; utilityTypes: number;
    sla: { priority: string; hours: number; autoCloseHours: number }[] };
  jobs: { status: string; lastStartedAt: string | null; lastCompletedAt: string | null;
    lastFailedAt: string | null; consecutiveFailures: number };
  pendingNotifications: number;
}
