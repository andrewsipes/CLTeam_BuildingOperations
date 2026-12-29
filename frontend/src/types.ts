export type Role = 'Administrator' | 'BuildingManager' | 'Resident' | 'Technician';
export type WorkStatus = 'Submitted' | 'Triaged' | 'Assigned' | 'InProgress' | 'Resolved' | 'Closed' | 'Cancelled' | 'OnHold';
export interface Entity { id: string; version: string }
export interface Page<T> { items: T[]; total: number; page: number; pageSize: number }
export interface RoleGrant { id: string; role: Role; buildingId: string | null; version?: string }
export interface Profile { id: string; personId: string; roles: RoleGrant[]; localAccountsEnabled?: boolean }
export type BuildingStatus = 'Active' | 'Inactive';
export interface Building extends Entity { name: string; address: string; contact?: string; status?: BuildingStatus }
export type UnitType = 'Apartment' | 'Commercial' | 'Storage' | 'Parking';
export interface Floor extends Entity { number: number; name: string }
export interface Unit extends Entity {
  deletedAt?: string | null;
  buildingId: string; floorId: string; number: string; area: number;
  x: number; y: number; width: number; height: number; isCommonSpace: boolean;
  type?: UnitType | null; rooms?: number | null;
}
export interface BuildingMap {
  floors: Floor[]; units: Unit[]; occupiedUnitIds: string[] | null; openWorkOrderUnitIds: string[];
  unitStatuses: UnitStatus[];
  features?: LayoutFeature[];
}
export type LayoutFeatureKind = 'Stairwell' | 'Elevator' | 'Corridor' | 'Wall';
export interface LayoutFeature extends Entity {
  buildingId: string; floorId: string; kind: LayoutFeatureKind; label: string;
  x: number; y: number; width: number; height: number; quarterTurns: number;
}
export interface UnitStatus {
  unitId: string; occupancy: 'Occupied' | 'Vacant' | null;
  operationalState: 'Normal' | 'OpenIssue' | 'UnderMaintenance' | 'Unavailable';
}
export interface WorkOrder extends Entity {
  buildingId: string; unitId: string; title: string; description: string;
  status: WorkStatus; priority: string; dueAt: string; reportedBy: string;
  technicianId: string | null; slaBreached: boolean;
}
export interface TextEntry { id: string; text: string; at: string; authorName?: string | null }
export interface WorkDetail {
  workOrder: WorkOrder; assignedTechnician: { id: string; displayName: string } | null;
  history: { status: WorkStatus; at: string; actorName?: string | null }[];
  comments: TextEntry[]; attachments: { id: string; contentType: string }[];
  canReopen: boolean; reopenUntil: string | null; unitArchived?: boolean;
}
export interface Statement extends Entity { unitId: string; householdId: string; total: number; overdue: boolean }
export interface StatementDetail { statement: Statement; lines: { description: string; amount: number }[]; paid: number }
export interface Preview { unitId: string; householdId: string; total: number; lines: { description: string; amount: number }[]; fingerprint: string; dueDate: string }
export interface Person { id: string; displayName: string; accountId?: string | null }
export interface Account extends Entity { personId: string; objectId: string; enabled: boolean; userName?: string | null }
export interface Household extends Entity { name: string }
export interface Ownership extends Entity { unitId: string; personId: string; personName: string; from: string; until: string | null }
export interface HouseholdMember extends Entity { personName: string; from: string; until: string | null }
export interface Occupancy extends Entity { leaseId: string; householdName: string; from: string; until: string | null }
export interface Meter extends Entity { serialNumber: string; utility: string; unitId: string | null; retiredOn?: string | null; installedOn?: string | null; unitOfMeasure?: string | null }
export interface Reading { id: string; date: string; value: number }
export interface Tariff { id: string; utility: string; effectiveFrom: string; rate: number }
export interface BillingRun { id: string; from: string; until: string; issuedAt: string; sharedCost: number; allocation: string; dueDate: string }
export interface Announcement extends Entity {
  buildingId: string; floorId: string | null; title: string; body: string; publishAt: string; expiresAt: string;
  targetRole: Role | null; published: boolean; expired: boolean;
}
export interface Notification { id: string; kind: string; resourceId: string; at: string; read: boolean }
export interface Audit { id: string; action: string; entityType: string; resourceId: string; actorId: string | null; actorType: string; actorName: string | null; at: string; correlationId: string; outcome: string; changesJson: string }
export interface Sla { priority: string; hours: number; autoCloseHours: number }
export interface CatalogEntry { id: string; kind: 'Category' | 'UtilityType'; name: string; enabled: boolean }
export interface Dashboard { openWorkOrders: number; overdueWorkOrders: number; outstandingBalance: number; unreadNotifications: number }
export interface RuntimeConfig { mode: 'Local' | 'Entra' }
export type Api = <T>(path: string, method?: string, body?: unknown) => Promise<T>;
