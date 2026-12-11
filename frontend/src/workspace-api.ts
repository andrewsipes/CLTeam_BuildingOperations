import type * as Model from './types';
import type { paths } from './generated/openapi';

// These successful responses are still missing schemas in the published contract.
type UndocumentedPages = {
  '/accounts': Model.Account;
  '/announcements': Model.Announcement;
  '/billing-runs': Model.BillingRun;
  '/buildings/{buildingId}/households': Model.Household;
  '/buildings/{buildingId}/leases': Model.BuildingLease;
  '/buildings/{id}/maintenance-units': Model.Unit;
  '/buildings/{buildingId}/people': Model.Person;
  '/buildings/{buildingId}/residents': Model.Person;
  '/buildings/{buildingId}/technicians': Model.Person;
  '/households/{id}/members': Model.HouseholdMember;
  '/meters': Model.Meter;
  '/people': Model.Person;
  '/statements': Model.Statement;
  '/tariffs': Model.Tariff;
  '/units/{id}/leases': Model.Lease;
  '/units/{id}/occupancy': Model.Occupancy;
  '/units/{id}/owners': Model.Ownership;
  '/work-orders': Model.WorkOrder;
  '/work-orders/{id}/internal-notes': Model.TextEntry;
};

type UndocumentedReads = { [P in keyof UndocumentedPages]: Model.Page<UndocumentedPages[P]> } & {
  '/accounts/{id}/roles': Model.RoleGrant[];
  '/buildings/{id}/map': Model.BuildingMap;
  '/dashboard': Model.Dashboard;
  '/maintenance-categories': { id: string; name: string }[];
  '/me': Model.Profile;
  '/settings/catalog': Model.CatalogEntry[];
  '/settings/sla': Model.Sla[];
  '/statements/{id}': Model.StatementDetail;
  '/work-orders/{id}': Model.WorkDetail;
};

type UndocumentedPostResults = {
  '/billing-runs/preview': Model.Preview[];
  '/buildings/{buildingId}/residents': { personId: string; householdId: string; leaseId: string };
  '/households': Model.Household;
  '/people': Model.Person;
};

type Operations = {
  [P in keyof paths as P extends `/api/v1${infer Path}` ? Path : never]: paths[P];
};
type Method = 'get' | 'post' | 'put' | 'delete';
type Routes<M extends Method> = {
  [P in keyof Operations]: Operations[P] extends Record<M, object> ? P : never;
}[keyof Operations];
type Operation<P extends keyof Operations, M extends Method> =
  Operations[P] extends Record<M, infer Value> ? Value : never;
type Content<T> = T extends { content: { 'application/json': infer Json } } ? Json : never;
type Input<T> = T extends { requestBody: { content: { 'multipart/form-data': object } } } ? FormData :
  T extends { requestBody: infer Request } ? Content<Request> : undefined;
type Output<T> = T extends { responses: infer Responses } ?
  Content<Responses[Extract<200 | 201 | 202, keyof Responses>]> : never;

// ASP.NET accepts stringified numbers in requests but emits JSON numbers in responses.
type JsonOutput<T> = [T] extends [number | string | null] ?
  number extends T ? Exclude<T, string> : T :
  T extends object ? { [K in keyof T]: JsonOutput<T[K]> } : T;
type Result<P extends keyof Operations, M extends Method, Fallback> =
  [Output<Operation<P, M>>] extends [never] ?
    P extends keyof Fallback ? Fallback[P] : unknown : JsonOutput<Output<Operation<P, M>>>;
type Reads = {
  [P in Routes<'get'> as unknown extends Result<P, 'get', UndocumentedReads> ? never : P]:
    Result<P, 'get', UndocumentedReads>;
};
type Pages = {
  [P in keyof Reads as Reads[P] extends { items: readonly object[] } ? P : never]:
    Reads[P] extends { items: readonly (infer Item)[] } ? Item : never;
};
type Bodies<M extends Method> = { [P in Routes<M>]: Input<Operation<P, M>> };
type Posts = Bodies<'post'>;
type Puts = Bodies<'put'>;
type Deletes = Bodies<'delete'>;
export type BillingInput = Posts['/billing-runs'];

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
export type PeriodUpdatePath = Route<'/households/{householdId}/members/{id}' | '/leases/{leaseId}/occupancy/{id}' | '/units/{unitId}/owners/{id}'>;
export type VersionedDeletePath = Route<Exclude<keyof Deletes, '/accounts/{id}/roles/{roleId}'>>;
export type DownloadPath = Route<Extract<Routes<'get'>, '/buildings/{id}/work-orders.csv' | '/work-orders/{id}/attachments/{attachmentId}'>>;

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
): Promise<Result<Key<P, keyof Posts>, 'post', UndocumentedPostResults>> {
  return body.length ? api(path, 'POST', body[0]) : api(path, 'POST');
}

export function put<P extends PutPath>(api: Model.Api, path: P, body: Puts[Key<NoInfer<P>, keyof Puts>]):
  Promise<Result<Key<P, keyof Puts>, 'put', Record<never, never>>> {
  return api(path, 'PUT', body);
}

export function remove<P extends Route<keyof Deletes>>(api: Model.Api, path: P,
  ...body: Body<Deletes[Key<NoInfer<P>, keyof Deletes>]>
) {
  return body.length ? api(path, 'DELETE', body[0]) : api(path, 'DELETE');
}
