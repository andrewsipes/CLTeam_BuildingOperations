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

export function workspaceUrl(path: WorkspacePath, buildingId?: string, repairId?: string) {
  if (path === '/work-orders') return workOrdersHref(buildingId ?? '', repairId);
  return buildingId ? `${path}?${new URLSearchParams({ buildingId })}` : path;
}

export function signInQuery(path: WorkspacePath, buildingId?: string, repairId?: string) {
  const query = new URLSearchParams();
  if (path !== '/') query.set('next', path.slice(1));
  if (repairId) query.set('repair', repairId);
  if (buildingId) query.set('buildingId', buildingId);
  return query;
}

export function microsoftReturnQuery(path: WorkspacePath, buildingId?: string, repairId?: string, fragment = '') {
  if (path === '/' || (path === '/work-orders' && !repairId)) {
    const [screen, id, ...extra] = fragment.slice(1).split('/');
    if (isWorkspaceScreen(screen) && (path === '/' || screen === 'work-orders') && !extra.length &&
        (!id || (screen === 'work-orders' && isWorkOrderId(id)))) {
      return signInQuery(`/${screen}`, buildingId, id);
    }
  }
  return signInQuery(path, buildingId, repairId);
}
