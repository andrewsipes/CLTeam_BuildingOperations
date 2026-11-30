export type Role = 'Administrator' | 'BuildingManager' | 'Resident' | 'Technician';
export type WorkStatus = 'Submitted' | 'Triaged' | 'Assigned' | 'InProgress' | 'Resolved' | 'Closed' | 'Cancelled';
export interface Entity { id: string; version: string }
export interface Page<T> { items: T[]; total: number; page: number; pageSize: number }
export interface RoleGrant { id: string; role: Role; buildingId: string | null }
export interface Profile { id: string; personId: string; roles: RoleGrant[] }
export interface Building extends Entity { name: string; address: string }
export interface Floor extends Entity { number: number; name: string }
export interface Unit extends Entity {
  buildingId: string; floorId: string; number: string; area: number;
  x: number; y: number; width: number; height: number; isCommonSpace: boolean;
}
export interface BuildingMap {
  floors: Floor[]; units: Unit[]; occupiedUnitIds: string[] | null; openWorkOrderUnitIds: string[];
}
export interface WorkOrder extends Entity {
  buildingId: string; unitId: string; title: string; description: string;
  status: WorkStatus; priority: string; dueAt: string; reportedBy: string;
  technicianId: string | null; slaBreached: boolean;
}
export interface TextEntry { id: string; text: string; at: string }
export interface WorkDetail {
  workOrder: WorkOrder; history: { status: WorkStatus; at: string }[];
  comments: TextEntry[]; attachments: { id: string; contentType: string }[];
}
export interface Statement extends Entity { unitId: string; householdId: string; total: number; overdue: boolean }
export interface StatementDetail { statement: Statement; lines: { description: string; amount: number }[]; paid: number }
export interface Preview { unitId: string; householdId: string; total: number; lines: { description: string; amount: number }[]; fingerprint: string }
export interface Person { id: string; displayName: string }
export interface Account { id: string; personId: string; objectId: string; enabled: boolean }
export interface Lease extends Entity { householdId: string; from: string; until: string; monthlyRent: number; cancelled: boolean }
export interface Occupancy { id: string; leaseId: string; from: string; until: string | null }
export interface Meter extends Entity { serialNumber: string; utility: string; unitId: string | null }
export interface Reading { id: string; date: string; value: number }
export interface Tariff { id: string; utility: string; effectiveFrom: string; rate: number }
export interface Announcement {
  id: string; title: string; body: string; publishAt: string; expiresAt: string;
  targetRole: Role | null; published: boolean; expired: boolean;
}
export interface Notification { id: string; kind: string; resourceId: string; at: string; read: boolean }
export interface Audit { id: string; action: string; resourceId: string; actorId: string | null; at: string; correlationId: string }
export interface Sla { priority: string; hours: number; autoCloseHours: number }
export interface Dashboard { openWorkOrders: number; overdueWorkOrders: number; outstandingBalance: number; unreadNotifications: number }
export interface RuntimeConfig { mode?: 'Local' | 'Entra'; tenantId: string; clientId: string; apiScope: string }
export type Api = <T>(path: string, method?: string, body?: unknown) => Promise<T>;
