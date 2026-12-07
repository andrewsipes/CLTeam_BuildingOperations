import { ManagerDashboard, PlatformDashboard, ResidentDashboard } from '../dashboard-types';

const metering = {
  periodStart: '2026-12-01', activeMeters: 2, missingReadings: 1,
  meters: [{ id: 'meter', serialNumber: 'WATER-101', utility: 'water', readingDate: '2026-12-03', value: 245 }],
};
export const residentDashboard: ResidentDashboard = {
  units: [{ id: 'unit', number: '101', floor: 'First floor', area: 80 }],
  latestStatement: { id: 'statement', unit: '101', from: '2026-11-01', until: '2026-12-01',
    dueDate: '2026-12-10', issuedAt: '2026-12-01T10:00:00Z', total: 1300, paid: 300, balance: 1000 },
  outstandingBalance: 1120, metering,
};
export const managerDashboard: ManagerDashboard = {
  property: { name: 'Example building', floors: 2, residentialUnits: 12, sharedSpaces: 1,
    leasedUnits: 10, people: 24, currentOwners: 3 },
  workload: { open: 8, unassigned: 2, slaBreaches: 1, upToSevenDays: 5, eightToThirtyDays: 2, overThirtyDays: 1,
    byStatus: [{ label: 'Assigned', count: 8 }], byPriority: [{ label: 'High', count: 8 }] },
  finance: { outstandingBalance: 2345, statements: 24,
    recentRuns: [{ id: 'run', from: '2026-11-01', until: '2026-12-01', dueDate: '2026-12-10',
      issuedAt: '2026-12-01T10:00:00Z', sharedCost: 500 }] },
  metering, leases: { within30Days: 1, within60Days: 2, within90Days: 3,
    upcoming: [{ id: 'lease', unit: '101', household: 'Example household', until: '2026-12-31' }] },
  tariffs: [{ utility: 'water', effectiveFrom: '2026-11-01', rate: 2.5 }],
};
export const platformDashboard: PlatformDashboard = {
  accounts: 20, enabledAccounts: 18, disabledAccounts: 2, accountsWithoutRoles: 1,
  usersByRole: [{ label: 'Resident', count: 12 }, { label: 'Technician', count: 4 }],
  buildingCount: 1, buildings: [{ id: 'building', name: 'Example building', floors: 2, units: 12, openWorkOrders: 8 }],
  configuration: { categories: 5, utilityTypes: 3, sla: [{ priority: 'Urgent', hours: 4, autoCloseHours: 72 }] },
  jobs: { status: 'Failed', lastStartedAt: '2026-12-04T10:00:00Z', lastCompletedAt: null,
    lastFailedAt: '2026-12-04T10:01:00Z', consecutiveFailures: 1 }, pendingNotifications: 6,
};
