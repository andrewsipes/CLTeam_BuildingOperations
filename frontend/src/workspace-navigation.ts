import { isWorkOrderId, workOrdersHref } from './work-order-navigation';

export const workspaceScreens = {
  dashboard: 'Overview', properties: 'Properties', map: 'Floor map',
  'work-orders': 'Maintenance', billing: 'Billing', residents: 'Residents & leases',
  announcements: 'Announcements', notifications: 'Notifications', audit: 'Audit & export',
  administration: 'People & access', settings: 'Configuration',
} as const;

export type WorkspaceScreen = keyof typeof workspaceScreens;
export type WorkspacePath = '/' | `/${WorkspaceScreen}`;

export function isWorkspaceScreen(value: unknown): value is WorkspaceScreen {
  return typeof value === 'string' && Object.hasOwn(workspaceScreens, value);
}

export const isLeaseId = isWorkOrderId;

export function workspaceUrl(path: WorkspacePath, buildingId?: string, repairId?: string, leaseId?: string) {
  if (path === '/work-orders') return workOrdersHref(buildingId ?? '', repairId);
  const query = new URLSearchParams();
  if (buildingId) query.set('buildingId', buildingId);
  if (path === '/residents' && leaseId) query.set('leaseId', leaseId);
  return query.size ? `${path}?${query}` : path;
}

export function signInQuery(path: WorkspacePath, buildingId?: string, repairId?: string, leaseId?: string) {
  const query = new URLSearchParams();
  if (path !== '/') query.set('next', path.slice(1));
  if (repairId) query.set('repair', repairId);
  if (buildingId) query.set('buildingId', buildingId);
  if (path === '/residents' && leaseId) query.set('leaseId', leaseId);
  return query;
}

export function microsoftReturnQuery(path: WorkspacePath, buildingId?: string, repairId?: string, fragment = '', leaseId?: string) {
  if (path === '/' || (path === '/work-orders' && !repairId)) {
    const [screen, id, ...extra] = fragment.slice(1).split('/');
    if (isWorkspaceScreen(screen) && (path === '/' || screen === 'work-orders') && !extra.length &&
        (!id || (screen === 'work-orders' && isWorkOrderId(id)))) {
      return signInQuery(`/${screen}`, buildingId, id);
    }
  }
  return signInQuery(path, buildingId, repairId, leaseId);
}
