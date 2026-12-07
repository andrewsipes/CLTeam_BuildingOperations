import type * as Model from './types';
import type { ManagerDashboard, PlatformDashboard, ResidentDashboard } from './dashboard-types';

type Pages = {
  '/accounts': Model.Account;
  '/announcements': Model.Announcement;
  '/audit': Model.Audit;
  '/billing-runs': Model.BillingRun;
  '/buildings': Model.Building;
  '/buildings/{id}/households': Model.Household;
  '/buildings/{id}/leases': Model.BuildingLease;
  '/buildings/{id}/maintenance-units': Model.Unit;
  '/buildings/{id}/people': Model.Person;
  '/buildings/{id}/residents': Model.Person;
  '/buildings/{id}/technicians': Model.Person;
  '/households/{id}/members': Model.HouseholdMember;
  '/meters': Model.Meter;
  '/meters/{id}/readings': Model.Reading;
  '/notifications': Model.Notification;
  '/people': Model.Person;
  '/statements': Model.Statement;
  '/tariffs': Model.Tariff;
  '/units/{id}/leases': Model.Lease;
  '/units/{id}/occupancy': Model.Occupancy;
  '/units/{id}/owners': Model.Ownership;
  '/work-orders': Model.WorkOrder;
  '/work-orders/{id}/internal-notes': Model.TextEntry;
};

type Reads = { [P in keyof Pages]: Model.Page<Pages[P]> } & {
  '/accounts/{id}/roles': Model.RoleGrant[];
  '/auth/session': { signedIn: boolean; name: string };
  '/buildings/{id}/map': Model.BuildingMap;
  '/dashboard': Model.Dashboard;
  '/dashboard/administrator': PlatformDashboard;
  '/dashboard/manager': ManagerDashboard;
  '/dashboard/resident': ResidentDashboard;
  '/maintenance-categories': { id: string; name: string }[];
  '/me': Model.Profile;
  '/notifications/unread-count': { count: number };
  '/settings/catalog': Model.CatalogEntry[];
  '/settings/sla': Model.Sla[];
  '/statements/{id}': Model.StatementDetail;
  '/work-orders/{id}': Model.WorkDetail;
};

type Version = { version: string };
type BuildingInput = Pick<Model.Building, 'name' | 'address'>;
type UnitInput = Pick<Model.Unit, 'floorId' | 'number' | 'area' | 'x' | 'y' | 'width' | 'height' | 'isCommonSpace'>;
type AnnouncementInput = Pick<Model.Announcement, 'floorId' | 'targetRole' | 'title' | 'body' | 'publishAt' | 'expiresAt'>;
type Period = { from: string; until: string | null };
type Member = Period & { personId: string };
type RoleInput = { role: Model.Role; buildingId: string | null };
type Catalog = Pick<Model.CatalogEntry, 'kind' | 'name' | 'enabled'>;
type Person = { displayName: string };
type Account = { personId: string; objectId: string };
type LocalAccount = { personId: string; userName: string; password: string };
type MeterInput = Pick<Model.Meter, 'unitId' | 'serialNumber' | 'utility'>;
type LeaseInput = Pick<Model.Lease, 'householdId' | 'from' | 'until' | 'monthlyRent'>;
export type BillingInput = Omit<Model.BillingRun, 'id' | 'allocation'> & {
  buildingId: string;
  allocation: 'Equal' | 'FloorArea';
  expectedFingerprints?: string[];
};

type Posts = {
  '/accounts': Account;
  '/accounts/local': LocalAccount;
  '/accounts/{id}/roles': RoleInput;
  '/announcements': AnnouncementInput & { buildingId: string };
  '/auth/login': { userName: string; password: string };
  '/auth/logout': undefined;
  '/billing-runs': BillingInput;
  '/billing-runs/preview': BillingInput;
  '/buildings': BuildingInput;
  '/buildings/{id}/floors': Pick<Model.Floor, 'number' | 'name'>;
  '/buildings/{id}/people': Person;
  '/buildings/{id}/residents': Omit<LeaseInput, 'householdId'> & Person & { unitId: string; householdName: string };
  '/buildings/{id}/resident-invitations': Account;
  '/buildings/{id}/resident-invitations/local': LocalAccount;
  '/buildings/{id}/units': UnitInput;
  '/households': { buildingId: string; name: string };
  '/households/{id}/members': Member;
  '/leases/{id}/occupancy': Period;
  '/meters': MeterInput & { buildingId: string };
  '/meters/{id}/readings': Pick<Model.Reading, 'date' | 'value'>;
  '/notifications/{id}/read': undefined;
  '/notifications/{id}/unread': undefined;
  '/notifications/read-all': undefined;
  '/people': Person;
  '/settings/catalog': Catalog;
  '/statements/{id}/simulated-payments': { idempotencyKey: string; amount: number };
  '/tariffs': Omit<Model.Tariff, 'id'> & { buildingId: string };
  '/units/{id}/leases': LeaseInput;
  '/units/{id}/owners': Member;
  '/work-orders': Pick<Model.WorkOrder, 'unitId' | 'title' | 'description'> & { reportedBy?: string | null; categoryId?: string | null };
  '/work-orders/{id}/attachments': FormData;
  '/work-orders/{id}/comments': { text: string };
  '/work-orders/{id}/internal-notes': { text: string };
  '/work-orders/{id}/transitions': Version & { status: Model.WorkStatus };
};

type PostResults = {
  '/auth/login': { name: string };
  '/billing-runs/preview': Model.Preview[];
  '/buildings': Model.Building;
  '/buildings/{id}/residents': { personId: string; householdId: string; leaseId: string };
  '/households': Model.Household;
  '/people': Model.Person;
};

type Puts = {
  '/accounts/{id}/roles/{roleId}': RoleInput & Version;
  '/accounts/{id}/status': Version & { enabled: boolean };
  '/announcements/{id}': AnnouncementInput & Version;
  '/buildings/{id}': BuildingInput;
  '/buildings/{id}/floors/{floorId}': Pick<Model.Floor, 'number' | 'name'>;
  '/buildings/{id}/people/{personId}': Person;
  '/buildings/{id}/units/{unitId}': UnitInput;
  '/households/{id}': { name: string } & Version;
  '/households/{id}/members/{memberId}': Period & Version;
  '/leases/{id}': Pick<Model.Lease, 'from' | 'until' | 'monthlyRent' | 'cancelled'> & Version;
  '/leases/{id}/occupancy/{occupancyId}': Period & Version;
  '/meters/{id}': MeterInput & { retiredOn: string | null } & Version;
  '/settings/catalog/{id}': Catalog;
  '/settings/sla/{priority}': Pick<Model.Sla, 'hours' | 'autoCloseHours'>;
  '/units/{id}/owners/{ownerId}': Period & Version;
  '/work-orders/{id}/assignment': Version & { technicianId: string };
  '/work-orders/{id}/priority': Version & { priority: 'Low' | 'Normal' | 'High' | 'Urgent' };
};

type Deletes = {
  '/accounts/{id}/roles/{roleId}': undefined;
  '/announcements/{id}': Version;
  '/buildings/{id}': Version;
  '/buildings/{id}/floors/{floorId}': Version;
  '/buildings/{id}/units/{unitId}': Version;
};

type Route<P extends string> = P extends `${infer Head}{${string}}${infer Tail}` ? `${Head}${string}${Route<Tail>}` : P;
type WithQuery<P extends string> = P | `${P}?${string}`;
// Match segment by segment so a detail path cannot consume a nested endpoint.
type Match<Path extends string, Pattern extends string> =
  Path extends `${infer A}/${infer B}` ?
    Pattern extends `${infer X}/${infer Y}` ? A extends Route<X> ? Match<B, Y> : false : false :
    Pattern extends `${string}/${string}` ? false : Path extends Route<Pattern> ? true : false;
type Key<Path extends string, Keys extends string> = Path extends unknown ?
  Keys extends unknown ? Match<Path extends `${infer Base}?${string}` ? Base : Path, Keys> extends true ? Keys : never : never : never;

export type ReadPath = WithQuery<Route<keyof Reads>>;
export type PagedPath = WithQuery<Route<keyof Pages>>;
export type ReadResult<P extends ReadPath> = Reads[Key<P, keyof Reads>];
export type PageItem<P extends PagedPath> = Pages[Key<P, keyof Pages>];
export type PutPath = Route<keyof Puts>;
export type PeriodUpdatePath = Route<'/households/{id}/members/{memberId}' | '/leases/{id}/occupancy/{occupancyId}' | '/units/{id}/owners/{ownerId}'>;
export type VersionedDeletePath = Route<Exclude<keyof Deletes, '/accounts/{id}/roles/{roleId}'>>;
export type DownloadPath = `/buildings/${string}/work-orders.csv` | `/work-orders/${string}/attachments/${string}`;

export function withBuilding<P extends string>(path: P, buildingId: string): P | `${P}?buildingId=${string}` {
  return buildingId ? `${path}?buildingId=${encodeURIComponent(buildingId)}` : path;
}

export function read<P extends ReadPath>(api: Model.Api, path: P): Promise<ReadResult<P>> {
  return api(path);
}

export function readPage<P extends PagedPath>(api: Model.Api, path: P, page: number, pageSize: number): Promise<Model.Page<PageItem<P>>> {
  return api(`${path}${path.includes('?') ? '&' : '?'}page=${page}&pageSize=${pageSize}`);
}

type Body<T> = T extends undefined ? [] : [body: T];

export function post<P extends Route<keyof Posts>>(api: Model.Api, path: P,
  ...body: Body<Posts[Key<NoInfer<P>, keyof Posts>]>
): Promise<Key<P, keyof PostResults> extends never ? unknown : PostResults[Key<P, keyof PostResults>]> {
  return body.length ? api(path, 'POST', body[0]) : api(path, 'POST');
}

export function put<P extends PutPath>(api: Model.Api, path: P, body: Puts[Key<NoInfer<P>, keyof Puts>]) {
  return api(path, 'PUT', body);
}

export function remove<P extends Route<keyof Deletes>>(api: Model.Api, path: P,
  ...body: Body<Deletes[Key<NoInfer<P>, keyof Deletes>]>
) {
  return body.length ? api(path, 'DELETE', body[0]) : api(path, 'DELETE');
}
