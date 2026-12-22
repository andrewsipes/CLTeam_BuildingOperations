import React from 'react';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { Application } from './context';
import { DashboardPage } from './dashboard';
import { Profile, Role, WorkOrder } from './types';
import { managerDashboard, platformDashboard, residentDashboard } from './test/dashboard-data';
import { openSessionChangeChannel } from './auth';
import { ApiError } from './api';

beforeEach(() => window.localStorage.clear());

const grant = (role: Role, buildingId = 'building') => ({
  id: `${role}-${buildingId}`, role, buildingId: role === 'Administrator' ? null : buildingId,
});
const contact = { displayName: 'Synthetic resident', email: 'resident@example.invalid', phone: '+1 202-555-0101' };
const contactPath = '/me/profile?expectedAccountId=user';
const repair = (id: string, changes: Partial<WorkOrder> = {}): WorkOrder => ({
  id, version: 'v1', buildingId: 'building', unitId: 'unit', title: id, description: '',
  status: 'Assigned', priority: 'Normal', dueAt: '2026-12-04T10:00:00Z',
  reportedBy: 'user', technicianId: 'user', slaBreached: false, ...changes,
});
function setup(roles: Profile['roles'], work: WorkOrder[] = [], responses: Record<string, unknown> = {}) {
  let userId = 'user', layoutVersion = 0;
  const layouts = new Map<string, unknown>();
  const api = vi.fn().mockImplementation(async (path: string, method?: string, body?: { layout: unknown }) => {
    if (path in responses) return responses[path];
    if (path === '/me') return { id: userId, personId: 'person', roles };
    if (path.startsWith('/me/profile?')) return contact;
    if (path === '/me/dashboard-layout') {
      if (method === 'PUT') layouts.set(userId, { layout: structuredClone(body!.layout), version: `v${++layoutVersion}` });
      return layouts.get(userId) || { layout: { order: [], sizes: {}, hidden: [] }, version: null };
    }
    if (path.startsWith('/dashboard/resident')) return residentDashboard;
    if (path.startsWith('/dashboard/manager')) return managerDashboard;
    if (path.startsWith('/dashboard/administrator')) return platformDashboard;
    if (path.startsWith('/dashboard')) return {
      openWorkOrders: 2, overdueWorkOrders: 1, outstandingBalance: 120, unreadNotifications: 3,
    };
    if (path.startsWith('/work-orders?')) return { items: work, total: work.length };
    if (path.endsWith('/map')) return {
      floors: [{ id: 'floor', name: 'First floor', number: 1 }],
      units: ['unit', 'other-unit'].map((id, i) => ({ id, floorId: 'floor', number: `10${i + 1}`,
        x: i * 100, y: 0, width: 90, height: 80 })),
      openWorkOrderUnitIds: ['unit', 'other-unit'], occupiedUnitIds: ['other-unit'],
      unitStatuses: ['unit', 'other-unit'].map(unitId => ({ unitId, occupancy: 'Occupied', operationalState: 'OpenIssue' })),
    };
    return { items: [], total: 0 };
  });
  const refresh = vi.fn();
  const download = vi.fn().mockResolvedValue(undefined);
  function View({ buildingId = 'building', revision = 0, userId: currentUserId = 'user' }: { buildingId?: string; revision?: number; userId?: string }) {
    userId = currentUserId;
    return <Application.Provider value={{
      api, profile: { id: userId, personId: 'person', roles }, buildingId, revision, refresh,
      buildings: [{ id: 'building', name: 'Example building', address: 'Example', version: 'v1' }],
      download, unreadCount: 3,
    }}><DashboardPage /></Application.Provider>;
  }
  return { ...render(<View />), api, refresh, download, View };
}
test('resident home shows personal requests and relevant destinations without staff controls or calls', async () => {
  const repairId = '00000000-0000-4000-8000-000000000001';
  const { api } = setup([grant('Resident')], [
    repair(repairId, { title: 'My tap' }), repair('Other request', { reportedBy: 'someone-else' }),
    repair('Closed request', { status: 'Closed' }),
  ]);
  expect(await screen.findByRole('link', { name: 'My tap' })).toHaveAttribute('href', `/work-orders/${repairId}?buildingId=building`);
  expect(screen.queryByText('Other request')).not.toBeInTheDocument();
  expect(screen.queryByText('Closed request')).not.toBeInTheDocument();
  expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Resident home');
  for (const [name, path] of [['My unit & household', '/residents'], ['Submit a request or open a timeline', '/work-orders'],
    ['View meters and record readings', '/billing'], ['Statements & simulated payments', '/billing']])
    expect(screen.getByRole('link', { name })).toHaveAttribute('href', `${path}?buildingId=building`);
  expect(screen.getByText('Outstanding balance')).toBeInTheDocument();
  expect(screen.getByText('Unit 101')).toBeInTheDocument();
  expect(screen.getByText('1,120.00')).toBeInTheDocument();
  expect(screen.getByText('1,000.00')).toBeInTheDocument();
  expect(screen.getByText(/245 · 2026-12-03/)).toBeInTheDocument();
  expect(screen.queryByText('Unit Lobby')).not.toBeInTheDocument();
  expect(screen.getByText('No announcements available.')).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: /audit|assign|configuration/i })).not.toBeInTheDocument();
  expect(api.mock.calls.every(([path]) => /^\/(me(?:$|\/(?:dashboard-layout|profile))|dashboard|work-orders|announcements|notifications)/.test(path))).toBe(true);
});

test('resident contact details recover independently and disappear when the account changes', async () => {
  const first = Promise.withResolvers<typeof contact>();
  const responses: Record<string, unknown> = { [contactPath]: first.promise };
  const { api, rerender, View } = setup([grant('Resident')], [], responses);
  const widget = () => within(screen.getByRole('region', { name: 'My profile & access' }));
  expect(widget().getByRole('status')).toHaveTextContent('Loading your contact details');
  await waitFor(() => expect(api).toHaveBeenCalledWith(contactPath));
  first.reject(new Error('Synthetic contact read failed'));
  expect(await widget().findByRole('alert')).toHaveTextContent('Synthetic contact read failed');
  expect(widget().getByText(/current role assignments/)).toBeVisible();
  responses[contactPath] = contact;
  rerender(<View revision={1} />);
  expect(await widget().findByText(contact.email)).toBeVisible();
  expect(widget().getByText(contact.displayName)).toBeVisible();
  expect(widget().getByText(contact.phone)).toBeVisible();

  const next = Promise.withResolvers<typeof contact>();
  responses['/me/profile?expectedAccountId=second-user'] = next.promise;
  rerender(<View revision={1} userId="second-user" />);
  expect(widget().queryByText(contact.email)).not.toBeInTheDocument();
  next.resolve({ ...contact, email: 'second-resident@example.invalid' });
  expect(await widget().findByText('second-resident@example.invalid')).toBeVisible();
});

test('refresh clears contact details and waits for a verified workspace account', async () => {
  const identity = Promise.withResolvers<{ id: string }>();
  const responses: Record<string, unknown> = {};
  const { api, rerender, View } = setup([grant('Resident')], [], responses);
  expect(await screen.findByText(contact.email)).toBeVisible();
  api.mockClear();
  responses['/me'] = identity.promise;
  responses[contactPath] = { ...contact, email: 'different-resident@example.invalid' };
  rerender(<View revision={1} />);
  expect(screen.queryByText(contact.email)).not.toBeInTheDocument();
  await waitFor(() => expect(api).toHaveBeenCalledWith('/me'));
  expect(api.mock.calls.some(([path]) => path.startsWith('/me/profile'))).toBe(false);
  identity.resolve({ id: 'different-account' });
  expect(await screen.findByRole('alert')).toHaveTextContent('Your signed-in account changed.');
  expect(screen.queryByText('different-resident@example.invalid')).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.startsWith('/me/profile'))).toBe(false);
});

test('an account change during the contact request discards the response', async () => {
  const pending = Promise.withResolvers<typeof contact>();
  const responses: Record<string, unknown> = { [contactPath]: pending.promise };
  const { api } = setup([grant('Resident')], [], responses);
  await waitFor(() => expect(api).toHaveBeenCalledWith(contactPath));
  responses['/me'] = { id: 'different-account' };
  pending.resolve({ ...contact, email: 'different-resident@example.invalid' });
  expect(await screen.findByRole('alert')).toHaveTextContent('Your signed-in account changed.');
  expect(screen.queryByText('different-resident@example.invalid')).not.toBeInTheDocument();
});

test('a contact request from a transient account switch is bound to the workspace account', async () => {
  const rejected = Promise.withResolvers<typeof contact>();
  const differentEmail = 'different-resident@example.invalid';
  const { api } = setup([grant('Resident')], [], {
    '/me/profile': { ...contact, email: differentEmail },
    [contactPath]: rejected.promise,
  });
  // Both /me calls would see the original account; the cookie is different only on the contact request.
  await waitFor(() => expect(api).toHaveBeenCalledWith(contactPath));
  rejected.reject(new ApiError(403, 'The requested operation is not permitted.'));
  expect(await screen.findByRole('alert')).toHaveTextContent('The requested operation is not permitted.');
  expect(screen.queryByText(differentEmail)).not.toBeInTheDocument();
});

test('cross-tab and visibility changes clear contact details until reverified', async () => {
  const responses: Record<string, unknown> = {};
  const { api } = setup([grant('Resident')], [], responses);
  const channel = openSessionChangeChannel()!;
  try {
    expect(await screen.findByText(contact.email)).toBeVisible();
    const identity = Promise.withResolvers<{ id: string }>();
    responses['/me'] = identity.promise;
    channel.postMessage(null);
    await waitFor(() => expect(screen.queryByText(contact.email)).not.toBeInTheDocument());
    identity.resolve({ id: 'user' });
    expect(await screen.findByText(contact.email)).toBeVisible();

    const hidden = vi.spyOn(document, 'hidden', 'get').mockReturnValue(true);
    try {
      fireEvent(document, new Event('visibilitychange'));
      expect(screen.queryByText(contact.email)).not.toBeInTheDocument();
      api.mockClear();
      hidden.mockReturnValue(false);
      responses['/me'] = Promise.resolve({ id: 'signed-out' });
      fireEvent(document, new Event('visibilitychange'));
      expect(await screen.findByRole('alert')).toHaveTextContent('Your signed-in account changed.');
      expect(api.mock.calls.some(([path]) => path.startsWith('/me/profile'))).toBe(false);
    } finally { hidden.mockRestore(); }
  } finally { channel.close(); }
});

test('without BroadcastChannel, blur clears contacts and focus requires fresh identity', async () => {
  vi.stubGlobal('BroadcastChannel', undefined);
  const focus = vi.spyOn(document, 'hasFocus').mockReturnValue(true);
  try {
    const responses: Record<string, unknown> = {};
    const { api } = setup([grant('Resident')], [], responses);
    expect(await screen.findByText(contact.email)).toBeVisible();
    focus.mockReturnValue(false);
    fireEvent.blur(window);
    expect(screen.queryByText(contact.email)).not.toBeInTheDocument();
    api.mockClear();
    responses['/me'] = { id: 'different-account' };
    focus.mockReturnValue(true);
    fireEvent.focus(window);
    expect(await screen.findByRole('alert')).toHaveTextContent('Your signed-in account changed.');
    expect(api.mock.calls.some(([path]) => path.startsWith('/me/profile'))).toBe(false);
  } finally {
    focus.mockRestore();
    vi.unstubAllGlobals();
  }
});
test('technician map reports pending assignments after floor geometry is ready', async () => {
  const work = Promise.withResolvers<{ items: WorkOrder[]; total: number }>();
  setup([grant('Technician')], [], {
    '/work-orders?buildingId=building&sort=due&page=1&pageSize=100': work.promise,
  });
  const map = within(screen.getByRole('region', { name: 'Assigned work by floor' }));
  expect(await map.findByText('Loading assignments for the floor map...')).toHaveAttribute('role', 'status');
  expect(map.queryByRole('img')).not.toBeInTheDocument();
  work.resolve({ items: [repair('Synthetic assignment')], total: 1 });
  expect(await map.findByRole('img', { name: 'First floor unit layout' })).toBeVisible();
  expect(map.queryByRole('status')).not.toBeInTheDocument();
});

test('technician deadline buttons default to today plus overdue, filter the queue and label row urgency', async () => {
  const repairId = '00000000-0000-4000-8000-000000000002';
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(new Date(2026, 11, 4, 12));
  try {
    setup([grant('Technician')], [
      repair('Due today', { dueAt: new Date(2026, 11, 4, 16).toISOString() }),
      repair(repairId, { title: 'Late work', dueAt: new Date(2026, 11, 3, 10).toISOString() }),
      repair('Earlier today', { dueAt: new Date(2026, 11, 4, 9).toISOString() }),
      repair('Future work', { dueAt: new Date(2026, 11, 5, 10).toISOString() }),
      repair('Unassigned to me', { technicianId: 'other' }), repair('Resolved work', { status: 'Resolved' }),
      repair('Closed work', { status: 'Closed' }), repair('Cancelled work', { status: 'Cancelled' }),
    ]);
    expect(await screen.findByRole('link', { name: 'Late work' })).toHaveAttribute('href', `/work-orders/${repairId}?buildingId=building`);
    expect(screen.getByRole('link', { name: 'Open floor map' })).toHaveAttribute('href', '/map?buildingId=building');
    const open = screen.getByRole('button', { name: 'Open (4)' });
    const today = screen.getByRole('button', { name: 'Due today (2)' });
    const overdue = screen.getByRole('button', { name: 'Overdue (2)' });
    expect(open).toHaveAttribute('aria-pressed', 'false');
    expect(today).toHaveAttribute('aria-pressed', 'true');
    expect(overdue).toHaveAttribute('aria-pressed', 'true');
    expect(screen.queryByRole('link', { name: 'Future work' })).not.toBeInTheDocument();
    const todayRow = screen.getByRole('link', { name: 'Due today' }).closest('tr')!;
    const overdueRow = screen.getByRole('link', { name: 'Earlier today' }).closest('tr')!;
    expect(todayRow).toHaveClass('queue-deadline-today');
    expect(within(todayRow).getByText('Due today', { selector: 'strong' })).toBeInTheDocument();
    expect(overdueRow).toHaveClass('queue-deadline-overdue');
    expect(within(overdueRow).getByText('Overdue')).toBeInTheDocument();
    expect(overdueRow).not.toHaveClass('queue-deadline-today');
    fireEvent.click(overdue);
    expect(screen.getByRole('link', { name: 'Due today' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Late work' })).not.toBeInTheDocument();
    fireEvent.click(today);
    expect(screen.getByText('No matching open work orders.')).toBeInTheDocument();
    fireEvent.click(overdue);
    expect(screen.getByRole('link', { name: 'Late work' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Due today' })).not.toBeInTheDocument();
    fireEvent.click(open);
    expect(open).toHaveAttribute('aria-pressed', 'true');
    expect(today).toHaveAttribute('aria-pressed', 'false');
    expect(overdue).toHaveAttribute('aria-pressed', 'false');
    expect(screen.getByRole('link', { name: 'Future work' }).closest('tr')).not.toHaveAttribute('class');
    fireEvent.click(today);
    expect(open).toHaveAttribute('aria-pressed', 'false');
    expect(screen.queryByRole('link', { name: 'Future work' })).not.toBeInTheDocument();
    expect(screen.queryByText('Unassigned to me')).not.toBeInTheDocument();
    expect(screen.queryByText('Resolved work')).not.toBeInTheDocument();
    expect(screen.queryByText('Closed work')).not.toBeInTheDocument();
    expect(screen.queryByText('Cancelled work')).not.toBeInTheDocument();
    expect(screen.queryByText('Outstanding balance')).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /billing|statement|submit|audit/i })).not.toBeInTheDocument();
  } finally { vi.useRealTimers(); }
});
test('manager sees building operations but not administrator access management', async () => {
  const { api } = setup([grant('BuildingManager')], [repair('Needs triage', { technicianId: null })]);
  await screen.findByRole('link', { name: 'Needs triage' });
  for (const [name, path] of [['Triage & assign work orders', '/work-orders'], ['Persons, ownership & leases', '/residents'],
    ['View audit trail', '/audit'], ['Preview billing, issue statements & review payments', '/billing']])
    expect(screen.getByRole('link', { name })).toHaveAttribute('href', `${path}?buildingId=building`);
  expect(screen.queryByRole('region', { name: 'Platform dashboard' })).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.startsWith('/accounts'))).toBe(false);
  expect(api).toHaveBeenCalledWith('/dashboard/manager?buildingId=building');
  for (const heading of ['Building & occupancy', 'Maintenance overview', 'Leases expiring',
    'Meters & readings', 'Current tariffs', 'Billing runs & balances', '2D floor map'])
    expect(screen.getByRole('region', { name: heading })).toBeInTheDocument();
  expect(screen.getByText('2,345.00')).toBeInTheDocument();
  expect(screen.getByText(/Example household · Ends 2026-12-31/)).toBeInTheDocument();
  expect(screen.getByText(/Common expenses: 500.00/)).toBeInTheDocument();
});
test('administrator gets oversight, not implicitly granted manager or resident actions', async () => {
  const { api, refresh, rerender, View } = setup([grant('Administrator')]);
  await screen.findByRole('region', { name: 'Users & roles' });
  await screen.findByText('Failed');
  expect(screen.getByRole('link', { name: 'Users, roles & building assignments' })).toHaveAttribute('href', '/administration?buildingId=building');
  expect(screen.getByRole('link', { name: 'SLA policies, categories & utility types' })).toHaveAttribute('href', '/settings?buildingId=building');
  expect(screen.getByText(/This API instance since restart/)).toBeInTheDocument();
  expect(screen.getByText(/2 floors · 12 units · 8 open work orders/)).toBeInTheDocument();
  expect(screen.getByText(/Urgent: 4h deadline/)).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: /submit|simulated payments|triage|billing runs/i })).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.startsWith('/work-orders'))).toBe(false);
  fireEvent.click(screen.getByRole('button', { name: 'Refresh dashboard' }));
  expect(refresh).toHaveBeenCalledOnce();
  rerender(<View buildingId="" />);
  expect(await screen.findByRole('link', { name: 'Users, roles & building assignments' })).toHaveAttribute('href', '/administration');
  await waitFor(() => expect(api).toHaveBeenCalledWith('/dashboard'));
  expect(api).toHaveBeenCalledWith('/dashboard/administrator');
  expect(api).toHaveBeenCalledWith('/audit?page=1&pageSize=5');
});
test('additive roles remain building-scoped and clear data when building selection changes', async () => {
  const { rerender, View, api } = setup([grant('Resident'), grant('BuildingManager', 'other')], [repair('Personal request')]);
  await screen.findByRole('link', { name: 'Personal request' });
  expect(screen.queryByRole('region', { name: 'Building manager dashboard' })).not.toBeInTheDocument();
  await act(async () => rerender(<View buildingId="other" />));
  expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Building manager dashboard');
  expect(screen.queryByRole('region', { name: 'Resident home' })).not.toBeInTheDocument();
  expect(screen.queryByRole('link', { name: 'Personal request' })).not.toBeInTheDocument();
  await waitFor(() => expect(api).toHaveBeenCalledWith('/dashboard/manager?buildingId=other'));
  await act(async () => rerender(<View buildingId="unassigned" />));
  expect(screen.getByText(/No dashboard role applies/)).toBeInTheDocument();
  expect(screen.queryByRole('region', { name: 'Building manager dashboard' })).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.includes('buildingId=unassigned'))).toBe(false);
});
test('multiple roles share one pool while personal and operational queues retain their boundaries', async () => {
  setup([grant('BuildingManager'), grant('Technician')], [
    repair('My work'), repair('Other work', { technicianId: 'other', unitId: 'other-unit' }),
  ]);
  const manager = screen.getByRole('region', { name: 'Open work orders' });
  const technician = screen.getByRole('region', { name: 'Assigned work' });
  await within(manager).findByRole('link', { name: 'Other work' });
  await within(technician).findByRole('link', { name: 'My work' });
  expect(within(technician).queryByRole('link', { name: 'Other work' })).not.toBeInTheDocument();
  const map = await within(screen.getByRole('region', { name: 'Assigned work by floor' })).findByRole('img', { name: 'First floor unit layout' });
  expect(map.querySelectorAll('rect')[0]).toHaveAttribute('fill', '#f5be72');
  expect(map.querySelectorAll('rect')[1]).toHaveAttribute('fill', '#e1e6eb');
});
test('failed dashboard loads show errors rather than healthy zero values and retry on refresh', async () => {
  const { api, rerender, View } = setup([grant('Technician')]);
  await screen.findByText('Unread notifications');
  api.mockRejectedValue(new Error('Dashboard is unavailable.'));
  rerender(<View revision={1} />);
  await waitFor(() => expect(screen.getAllByRole('alert')).toHaveLength(4));
  expect(screen.queryByText('Unread notifications')).not.toBeInTheDocument();
  expect(screen.queryByText('No matching open work orders.')).not.toBeInTheDocument();
});
test('a failed resident summary leaves independent requests and announcements available', async () => {
  const { api, rerender, View } = setup([grant('Resident')], [repair('My tap')]);
  await screen.findByText('1,120.00');
  const previous = api.getMockImplementation()!;
  api.mockImplementation((path: string) => path.startsWith('/dashboard/resident')
    ? Promise.reject(new Error('Statement summary unavailable.')) : previous(path));
  rerender(<View revision={1} />);
  expect(await screen.findByRole('alert')).toHaveTextContent('Statement summary unavailable.');
  expect(await screen.findByRole('link', { name: 'My tap' })).toBeInTheDocument();
  expect(screen.getByText('No announcements available.')).toBeInTheDocument();
  expect(screen.queryByText('1,120.00')).not.toBeInTheDocument();
});
test('switching resident buildings removes old financial and unit data while the new request is pending', async () => {
  const { api, rerender, View } = setup([grant('Resident'), grant('Resident', 'other')]);
  await screen.findByText('1,120.00');
  const previous = api.getMockImplementation()!;
  api.mockImplementation((path: string) => path.includes('buildingId=other') ? new Promise(() => {}) : previous(path));
  await act(async () => rerender(<View buildingId="other" />));
  expect(screen.queryByText('1,120.00')).not.toBeInTheDocument();
  expect(screen.queryByText('Unit 101')).not.toBeInTheDocument();
  expect(screen.queryByText('No current lease. Contact your building manager.')).not.toBeInTheDocument();
});
test('technician status, priority and deadline filters combine without changing queue totals', async () => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(new Date(2026, 11, 4, 12));
  try {
    setup([grant('Technician')], [
      repair('Held urgent repair', { status: 'OnHold', priority: 'Urgent', dueAt: new Date(2026, 11, 4, 9).toISOString() }),
      repair('Normal held repair', { status: 'OnHold', dueAt: new Date(2026, 11, 4, 16).toISOString() }),
      repair('Assigned urgent repair', { priority: 'Urgent', dueAt: new Date(2026, 11, 3, 10).toISOString() }),
    ]);
    await screen.findByRole('link', { name: 'Held urgent repair' });
    fireEvent.change(screen.getByLabelText('Queue status'), { target: { value: 'OnHold' } });
    fireEvent.change(screen.getByLabelText('Queue priority'), { target: { value: 'Urgent' } });
    fireEvent.click(screen.getByRole('button', { name: 'Overdue (2)' }));
    expect(screen.getByRole('link', { name: 'Held urgent repair' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Normal held repair' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Assigned urgent repair' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Open (3)' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Overdue (2)' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Due today (2)' })).toBeInTheDocument();
    expect(screen.getByText('Unit 101 · First floor')).toBeInTheDocument();
  } finally { vi.useRealTimers(); }
});
test('technician can reach every assigned request and queue changes reset pagination', async () => {
  setup([grant('Technician')], Array.from({ length: 12 }, (_, i) => repair(`Repair ${i + 1}`)));
  await screen.findByRole('link', { name: 'Repair 1' });
  expect(screen.queryByRole('link', { name: 'Repair 11' })).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Next' }));
  expect(screen.getByRole('link', { name: 'Repair 11' })).toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'Repair 12' })).toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Open (12)' }));
  expect(screen.getByText('Page 1 of 2 · 12 matching work orders')).toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Next' }));
  fireEvent.change(screen.getByLabelText('Search my queue'), { target: { value: 'Repair 1' } });
  expect(screen.getByText('Page 1 of 1 · 4 matching work orders')).toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'Repair 1' })).toBeInTheDocument();
});
test('technician quick actions use lifecycle permissions and submit the current concurrency version', async () => {
  const { api, refresh } = setup([grant('Technician')], [
    repair('Assigned repair', { version: 'current-version' }),
    repair('Started repair', { status: 'InProgress' }), repair('Held repair', { status: 'OnHold' }),
    repair('Other technician', { technicianId: 'other' }), repair('Resolved repair', { status: 'Resolved' }),
  ]);
  const start = await screen.findByRole('form', { name: 'Start work: Assigned repair' });
  expect(screen.getByRole('form', { name: 'Put on hold: Started repair' })).toBeInTheDocument();
  expect(screen.getByRole('form', { name: 'Resolve repair: Started repair' })).toBeInTheDocument();
  expect(screen.getByRole('form', { name: 'Resume work: Held repair' })).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: /triage|assign|reject|confirm|reopen/i })).not.toBeInTheDocument();
  expect(screen.queryByText('Other technician')).not.toBeInTheDocument();
  expect(screen.queryByText('Resolved repair')).not.toBeInTheDocument();
  fireEvent.submit(start);
  await waitFor(() => expect(refresh).toHaveBeenCalledOnce());
  expect(api).toHaveBeenCalledWith('/work-orders/Assigned repair/transitions', 'POST',
    { status: 'InProgress', version: 'current-version' });
});
test('a rejected technician quick action reports the failure and does not claim a successful update', async () => {
  const { api, refresh } = setup([grant('Technician')], [repair('Changed repair')]);
  const start = await screen.findByRole('form', { name: 'Start work: Changed repair' });
  const previous = api.getMockImplementation()!;
  api.mockImplementation((path: string) => path.endsWith('/transitions')
    ? Promise.reject(new Error('This repair changed. Refresh before trying again.')) : previous(path));
  fireEvent.submit(start);
  expect(await screen.findByRole('alert')).toHaveTextContent('This repair changed. Refresh before trying again.');
  expect(refresh).not.toHaveBeenCalled();
  expect(screen.queryByText('Completed successfully.')).not.toBeInTheDocument();
});
test('switching technician buildings clears old assignments and resets queue filters', async () => {
  const { api, rerender, View } = setup([grant('Technician'), grant('Technician', 'other')], [repair('Old assignment')]);
  await screen.findByRole('link', { name: 'Old assignment' });
  fireEvent.click(screen.getByRole('button', { name: 'Open (1)' }));
  fireEvent.change(screen.getByLabelText('Queue priority'), { target: { value: 'Urgent' } });
  const previous = api.getMockImplementation()!;
  api.mockImplementation((path: string) => path.startsWith('/work-orders?buildingId=other')
    ? Promise.resolve({ items: [repair('New assignment', { buildingId: 'other' })], total: 1 }) : previous(path));
  await act(async () => rerender(<View buildingId="other" />));
  expect(screen.queryByRole('link', { name: 'Old assignment' })).not.toBeInTheDocument();
  await screen.findByRole('link', { name: 'New assignment' });
  expect(screen.getByLabelText('Queue priority')).toHaveValue('');
  expect(screen.getByRole('button', { name: 'Due today (0)' })).toHaveAttribute('aria-pressed', 'true');
  expect(screen.getByRole('button', { name: 'Overdue (1)' })).toHaveAttribute('aria-pressed', 'true');
  expect(screen.getByRole('button', { name: 'Open (1)' })).toHaveAttribute('aria-pressed', 'false');
  await act(async () => rerender(<View buildingId="unassigned" />));
  expect(screen.queryByRole('button', { name: 'Start work' })).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.includes('buildingId=unassigned'))).toBe(false);
});
test('technician queue and quick actions remain available when location data fails', async () => {
  const { api, rerender, View } = setup([grant('Technician')], [repair('Accessible repair')]);
  await screen.findByRole('link', { name: 'Accessible repair' });
  const previous = api.getMockImplementation()!;
  api.mockImplementation((path: string) => path.endsWith('/map')
    ? Promise.reject(new Error('Floor map unavailable.')) : previous(path));
  rerender(<View revision={1} />);
  expect(await screen.findByRole('alert')).toHaveTextContent('Floor map unavailable.');
  expect(await screen.findByRole('button', { name: 'Start work' })).toBeInTheDocument();
  expect(screen.getByText('Location unavailable')).toBeInTheDocument();
});
test('manager occupancy is per selected building and every open status and priority remains visible at zero', async () => {
  setup([grant('BuildingManager')], [repair('Held request', { status: 'OnHold' })], {
    '/dashboard/manager?buildingId=building': { ...managerDashboard, workload: {
      ...managerDashboard.workload, byStatus: [{ label: 'OnHold', count: 8 }], byPriority: [],
    } },
  });
  const occupancy = await screen.findByRole('region', { name: 'Building & occupancy' });
  expect(within(occupancy).getByText('83.3%')).toBeInTheDocument();
  expect(within(occupancy).getByText('Vacant units').nextElementSibling).toHaveTextContent('2');
  const maintenance = screen.getByRole('region', { name: 'Maintenance overview' });
  expect(within(maintenance).getByText('In progress').nextElementSibling).toHaveTextContent('0');
  expect(within(maintenance).getByText('On hold').nextElementSibling).toHaveTextContent('8');
  const priorities = screen.getByRole('region', { name: 'Work priorities & ageing' });
  for (const priority of ['Urgent', 'High', 'Normal', 'Low'])
    expect(within(priorities).getByText(priority).nextElementSibling).toHaveTextContent('0');
  const requests = screen.getByRole('region', { name: 'Open work orders' });
  expect(await within(requests).findByText('On hold · Normal')).toBeInTheDocument();
  expect(screen.queryByText('OnHold')).not.toBeInTheDocument();
});
test('a building with no residential units has no misleading occupancy percentage', async () => {
  setup([grant('BuildingManager')], [], {
    '/dashboard/manager?buildingId=building': { ...managerDashboard,
      property: { ...managerDashboard.property, residentialUnits: 0, leasedUnits: 0 } },
  });
  const occupancy = await screen.findByRole('region', { name: 'Building & occupancy' });
  expect(within(occupancy).getByText('Not applicable (no residential units)')).toBeInTheDocument();
  expect(within(occupancy).getByText('Vacant units').nextElementSibling).toHaveTextContent('0');
  expect(within(occupancy).queryByText(/NaN|Infinity|0%/)).not.toBeInTheDocument();
});
test('resident summary keeps a named loading module and never substitutes empty data for a failure', async () => {
  const { api, rerender, View } = setup([grant('Resident')]);
  await screen.findByText('1,120.00');
  const previous = api.getMockImplementation()!;
  let reject!: (reason: Error) => void;
  api.mockImplementation((path: string) => path.startsWith('/dashboard/resident')
    ? new Promise((_, fail) => { reject = fail; }) : previous(path));
  rerender(<View revision={1} />);
  const summary = screen.getByRole('region', { name: 'Home & statement summary' });
  expect(within(summary).getByRole('status')).toHaveTextContent('Loading dashboard data');
  expect(screen.queryByText('1,120.00')).not.toBeInTheDocument();
  reject(new Error('Summary unavailable.'));
  expect(await within(summary).findByRole('alert')).toHaveTextContent('Summary unavailable.');
  expect(within(summary).getByText(/Refresh dashboard/)).toBeInTheDocument();
  expect(screen.queryByText('No statements issued to your household.')).not.toBeInTheDocument();
  expect(screen.getByRole('region', { name: 'Latest announcements' })).toBeInTheDocument();
});
test('administrator audit identifies the actor without inventing a system actor and empty configuration is explicit', async () => {
  setup([grant('Administrator')], [], {
    '/dashboard/administrator': { ...platformDashboard,
      configuration: { ...platformDashboard.configuration, sla: [] } },
    '/audit?page=1&pageSize=5': { total: 2, items: [
      { id: 'human', action: 'work_order.assigned', at: '2026-12-04T10:00:00Z', actorId: 'missing', actorName: null },
      { id: 'worker', action: 'work_order.closed', at: '2026-12-04T11:00:00Z', actorId: null, actorName: 'Scheduler' },
    ] },
  });
  const audit = await screen.findByRole('region', { name: 'Recent audit activity' });
  expect(await within(audit).findByText('work order assigned')).toBeInTheDocument();
  expect(within(audit).getByText(/Unknown user/)).toBeInTheDocument();
  expect(within(audit).getByText(/Scheduler/)).toBeInTheDocument();
  expect(await screen.findByText('No SLA policies configured.')).toBeInTheDocument();
});

describe('personal dashboard layouts', () => {
  const pool = () => screen.getByRole('region', { name: 'Dashboard modules' });
  async function saved() {
    await waitFor(() => expect(within(pool()).getByRole('button', { name: /Customize layout|Finish layout/ })).toBeEnabled());
  }
  async function customize() {
    await saved();
    fireEvent.click(within(pool()).getByRole('button', { name: 'Customize layout' }));
  }
  function dragBefore(section: HTMLElement, name: string, before: string) {
    const values = new Map<string, string>();
    const dataTransfer = {
      setData: (type: string, value: string) => values.set(type, value),
      getData: (type: string) => values.get(type) || '',
    };
    const handle = within(section).getByRole('button', { name: `Drag module: ${name}` });
    const target = within(section).getByRole('region', { name: before }).closest('.dashboard-module')!;
    fireEvent.dragStart(handle, { dataTransfer });
    fireEvent.dragOver(target, { dataTransfer });
    expect(target).toHaveClass('dashboard-module-drop-target');
    fireEvent.drop(target, { dataTransfer });
    fireEvent.dragEnd(handle, { dataTransfer });
  }

  test('manager can size and reorder modules without removing defaults, then restore the default layout', async () => {
    setup([grant('BuildingManager')]);
    const manager = pool();
    await within(manager).findByText('83.3%');
    const customize = within(manager).getByRole('button', { name: 'Customize layout' });
    await waitFor(() => expect(customize).toBeEnabled());
    fireEvent.click(customize);
    fireEvent.change(within(manager).getByLabelText('Width for Building & occupancy'), { target: { value: 'full' } });
    await saved();
    fireEvent.change(within(manager).getByLabelText('Height for Building & occupancy'), { target: { value: 'tall' } });
    await saved();
    expect(within(manager).queryByLabelText(/Position for/)).not.toBeInTheDocument();
    dragBefore(manager, 'Leases expiring', 'Building & occupancy');
    await saved();
    expect(manager.querySelector('[data-module]')).toHaveAttribute('data-module', 'Leases expiring');
    expect(within(manager).getByRole('region', { name: 'Building & occupancy' }).closest('.dashboard-module')).toHaveClass('dashboard-width-full', 'dashboard-height-tall');
    for (const name of ['Building & occupancy', 'Maintenance overview', 'Work priorities & ageing',
      'Leases expiring', 'Billing runs & balances', 'Meters & readings', 'Open work orders'])
      expect(within(manager).getByRole('region', { name })).toBeInTheDocument();
    fireEvent.click(within(manager).getByRole('button', { name: 'Reset layout' }));
    await saved();
    expect(manager.querySelector('[data-module]')).toHaveAttribute('data-module', 'Building & occupancy');
    expect(within(manager).getByRole('region', { name: 'Building & occupancy' }).closest('.dashboard-module')).toHaveClass('dashboard-width-small', 'dashboard-height-auto');
  });

  test('account placement survives remount and building changes but stays isolated by user', async () => {
    const { unmount, View } = setup([grant('Resident'), grant('Resident', 'other')]);
    const resident = pool();
    await within(resident).findByText('1,120.00');
    const customize = within(resident).getByRole('button', { name: 'Customize layout' });
    await waitFor(() => expect(customize).toBeEnabled());
    fireEvent.click(customize);
    fireEvent.click(within(resident).getByRole('button', { name: 'Move earlier: Latest statement & balance' }));
    await saved();
    fireEvent.change(within(resident).getByLabelText('Width for Latest statement & balance'), { target: { value: 'medium' } });
    await saved();
    unmount();
    const { rerender } = render(<View />);
    await waitFor(() => expect(pool().querySelector('[data-module]'))
      .toHaveAttribute('data-module', 'Latest statement & balance'));
    expect(screen.getByRole('region', { name: 'Latest statement & balance' }).closest('.dashboard-module')).toHaveClass('dashboard-width-medium');
    rerender(<View buildingId="other" />);
    await screen.findByText('1,120.00');
    await waitFor(() => expect(pool().querySelector('[data-module]')).toHaveAttribute('data-module', 'Latest statement & balance'));
    rerender(<View userId="another-user" />);
    await screen.findByText('1,120.00');
    await saved();
    expect(pool().querySelector('[data-module]')).toHaveAttribute('data-module', 'My unit');
  });

  test('saved layouts cannot introduce staff modules or hide new required modules', async () => {
    const { api } = setup([grant('Resident')], [], {
      '/me/dashboard-layout': { layout: { order: ['Recent audit activity', 'Latest statement & balance'], sizes: {} }, version: 'v1' },
    });
    await screen.findByText('1,120.00');
    expect(screen.getByRole('region', { name: 'My unit' })).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'My open requests' })).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'Latest announcements' })).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Recent audit activity' })).not.toBeInTheDocument();
    expect(api.mock.calls.some(([path]) => path.startsWith('/audit'))).toBe(false);
  });

  test.each(['not-json', JSON.stringify({ order: null }),
    JSON.stringify({ order: [], sizes: { 'My unit': { width: ['small'], height: 'auto' } } }),
    JSON.stringify({ order: [], sizes: {}, hidden: 'My unit' }),
    JSON.stringify({ order: [], sizes: {}, hidden: [4] }),
  ])('invalid saved layout %s reports a recoverable error without dropping required data', async stored => {
    const responses = { '/me/dashboard-layout': { layout: stored === 'not-json' ? stored : JSON.parse(stored), version: 'v1' } };
    const { api } = setup([grant('Resident')], [], responses);
    expect(await screen.findByRole('alert')).toHaveTextContent(/Saved dashboard .* invalid/);
    expect(await screen.findByText('1,120.00')).toBeInTheDocument();
    expect(within(pool()).getByRole('button', { name: 'Reset layout' })).toBeDisabled();
    responses['/me/dashboard-layout'] = { layout: { order: [], sizes: {}, hidden: [] }, version: 'v1' };
    fireEvent.click(screen.getByRole('button', { name: 'Reload saved layout' }));
    await saved();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(api.mock.calls.some(([, method]) => method === 'PUT')).toBe(false);
  });

  test('custom layouts preserve scoped CSV export and platform-wide administrator requests', async () => {
    const { api, download } = setup([grant('Administrator')]);
    await screen.findByText('Failed');
    const administrator = pool();
    const customize = within(administrator).getByRole('button', { name: 'Customize layout' });
    await waitFor(() => expect(customize).toBeEnabled());
    fireEvent.click(customize);
    dragBefore(administrator, 'Recent audit activity', 'Users & roles');
    await saved();
    fireEvent.click(within(administrator).getByRole('button', { name: 'Export work orders CSV' }));
    expect(download).toHaveBeenCalledWith('/buildings/building/work-orders.csv', 'work-orders.csv');
    expect(api).toHaveBeenCalledWith('/dashboard/administrator');
    expect(api).toHaveBeenCalledWith('/audit?page=1&pageSize=5');
    expect(api.mock.calls.some(([path]) => path.startsWith('/dashboard/administrator?'))).toBe(false);
  });

  test('named module selection persists hidden modules and restores their saved size and order', async () => {
    const { unmount, View } = setup([grant('Resident'), grant('Resident', 'other')]);
    let resident = pool();
    await within(resident).findByText('1,120.00');
    await waitFor(() => expect(within(resident).getByRole('button', { name: 'Customize layout' })).toBeEnabled());
    fireEvent.click(within(resident).getByRole('button', { name: 'Customize layout' }));
    const picker = within(resident).getByRole('group', { name: 'Choose modules' });
    expect(within(picker).getAllByRole('checkbox')).toHaveLength(7);
    expect(within(picker).queryByRole('checkbox', { name: 'Recent audit activity' })).not.toBeInTheDocument();
    fireEvent.change(within(resident).getByLabelText('Width for Latest statement & balance'), { target: { value: 'full' } });
    await saved();
    dragBefore(resident, 'Latest statement & balance', 'My unit');
    await saved();
    fireEvent.click(within(picker).getByRole('checkbox', { name: 'Latest statement & balance' }));
    await saved();
    expect(within(resident).queryByRole('region', { name: 'Latest statement & balance' })).not.toBeInTheDocument();
    expect(within(picker).getByRole('checkbox', { name: 'Latest statement & balance' })).not.toBeChecked();
    expect(within(resident).getByRole('region', { name: 'My open requests' })).toBeInTheDocument();
    unmount();
    const { rerender } = render(<View />);
    resident = pool();
    await within(resident).findByText('6 of 7 modules shown.', { exact: false });
    await saved();
    expect(within(resident).queryByRole('region', { name: 'Latest statement & balance' })).not.toBeInTheDocument();
    fireEvent.click(within(resident).getByRole('button', { name: 'Customize layout' }));
    fireEvent.click(within(resident).getByRole('checkbox', { name: 'Latest statement & balance' }));
    await saved();
    const statement = await within(resident).findByRole('region', { name: 'Latest statement & balance' });
    expect(statement.closest('.dashboard-module')).toHaveClass('dashboard-width-full');
    expect(resident.querySelector('[data-module]')).toHaveAttribute('data-module', 'Latest statement & balance');
    fireEvent.click(within(resident).getByRole('checkbox', { name: 'Latest statement & balance' }));
    await saved();
    rerender(<View buildingId="other" />);
    await saved();
    expect(screen.queryByRole('region', { name: 'Latest statement & balance' })).not.toBeInTheDocument();
    rerender(<View userId="other-user" />);
    await screen.findByText('1,120.00');
    expect(screen.getByRole('region', { name: 'Latest statement & balance' })).toBeInTheDocument();
  });

  test('empty selection is recoverable and reset re-enables all default modules', async () => {
    setup([grant('Technician')]);
    const technician = pool();
    const customize = within(technician).getByRole('button', { name: 'Customize layout' });
    await waitFor(() => expect(customize).toBeEnabled());
    fireEvent.click(customize);
    for (const checkbox of within(technician).getAllByRole('checkbox')) { fireEvent.click(checkbox); await saved(); }
    expect(technician.querySelector('[data-module]')).not.toBeInTheDocument();
    expect(within(technician).getByText(/No modules selected/)).toBeInTheDocument();
    fireEvent.click(within(technician).getByRole('button', { name: 'Finish layout' }));
    expect(within(technician).getByRole('button', { name: 'Customize layout' })).toBeEnabled();
    fireEvent.click(within(technician).getByRole('button', { name: 'Reset layout' }));
    await saved();
    expect(within(technician).getByRole('region', { name: 'Assigned work' })).toBeInTheDocument();
    expect(within(technician).getByRole('region', { name: 'Assigned work by floor' })).toBeInTheDocument();
  });

  test('role and shared modules drag within one pool and duplicate shared widgets are omitted', async () => {
    setup([grant('Resident'), grant('BuildingManager')]);
    await screen.findByText('1,120.00');
    await screen.findByText('83.3%');
    expect(screen.getAllByRole('button', { name: 'Customize layout' })).toHaveLength(1);
    expect(screen.getAllByRole('region', { name: 'Meters & readings' })).toHaveLength(1);
    expect(screen.getAllByRole('region', { name: 'Latest announcements' })).toHaveLength(1);
    await customize();
    fireEvent.click(screen.getByRole('checkbox', { name: 'Latest statement & balance' }));
    await saved();
    dragBefore(pool(), 'My notifications', 'Building & occupancy');
    await saved();
    expect(pool().querySelector('[data-module]')).toHaveAttribute('data-module', 'My notifications');
    expect(screen.getByRole('button', { name: 'Move earlier: My notifications' })).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Move later: My notifications' }));
    await saved();
    expect(pool().querySelector('[data-module]')).toHaveAttribute('data-module', 'Building & occupancy');
  });

  test('failed account loads block writes until retry and never overwrite an unknown saved layout', async () => {
    const responses = { '/me/dashboard-layout': Promise.reject(new Error('Account storage unavailable.')) as unknown };
    const { api } = setup([grant('Resident')], [], responses);
    expect(await screen.findByRole('alert')).toHaveTextContent('Account storage unavailable.');
    expect(await screen.findByText('1,120.00')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Customize layout' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Reset layout' })).toBeDisabled();
    responses['/me/dashboard-layout'] = { layout: { order: [], sizes: {}, hidden: [] }, version: null };
    fireEvent.click(screen.getByRole('button', { name: 'Reload saved layout' }));
    await saved();
    expect(api.mock.calls.some(([, method]) => method === 'PUT')).toBe(false);
  });

  test('failed saves retain the draft and retry with the last acknowledged account version', async () => {
    const { api } = setup([grant('Resident')]);
    await screen.findByText('1,120.00');
    await customize();
    const previous = api.getMockImplementation()!;
    let fail = true;
    api.mockImplementation((...args) => args[1] === 'PUT' && fail
      ? Promise.reject(new Error('Cannot save right now.')) : previous(...args));
    fireEvent.change(screen.getByLabelText('Width for My unit'), { target: { value: 'full' } });
    expect(await screen.findByRole('alert')).toHaveTextContent('Cannot save right now.');
    expect(screen.getByRole('region', { name: 'My unit' }).closest('.dashboard-module')).toHaveClass('dashboard-width-full');
    expect(screen.getByText(/Layout changes are not saved/)).toBeInTheDocument();
    fail = false;
    fireEvent.click(screen.getByRole('button', { name: 'Retry saving layout' }));
    await saved();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(screen.getByText(/Saved to your account across browsers and devices/)).toBeInTheDocument();
    const writes = api.mock.calls.filter(([, method]) => method === 'PUT');
    expect(writes).toHaveLength(2);
    expect(writes[1][2]).toEqual(writes[0][2]);
    fireEvent.change(screen.getByLabelText('Height for My unit'), { target: { value: 'tall' } });
    await saved();
    expect(api.mock.calls.filter(([, method]) => method === 'PUT').at(-1)?.[2].version).toBe('v1');
  });

  test('stale saves require a deliberate reload and preserve unavailable role preferences on movement', async () => {
    const responses = { '/me/dashboard-layout': { layout: {
      order: ['Assigned work', 'My unit'], hidden: ['Assigned work'],
      sizes: { 'Assigned work': { width: 'full', height: 'tall' } },
    }, version: 'v1' } };
    const { api } = setup([grant('Resident')], [], responses);
    await screen.findByText('1,120.00');
    await customize();
    fireEvent.click(screen.getByRole('button', { name: 'Move later: My unit' }));
    await saved();
    const request = api.mock.calls.find(([, method]) => method === 'PUT')?.[2];
    expect(request.layout.order).toContain('Assigned work');
    expect(request.layout.hidden).toEqual(['Assigned work']);
    expect(request.layout.sizes['Assigned work']).toEqual({ width: 'full', height: 'tall' });
    expect(screen.queryByRole('region', { name: 'Assigned work' })).not.toBeInTheDocument();
    const previous = api.getMockImplementation()!;
    api.mockImplementation((...args) => args[1] === 'PUT'
      ? Promise.reject(new Error('The record changed. Reload and retry.')) : previous(...args));
    fireEvent.change(screen.getByLabelText('Width for My unit'), { target: { value: 'medium' } });
    expect(await screen.findByRole('alert')).toHaveTextContent('The record changed.');
    fireEvent.click(screen.getByRole('button', { name: 'Reload saved layout' }));
    await saved();
    expect(screen.getByRole('region', { name: 'My unit' }).closest('.dashboard-module')).toHaveClass('dashboard-width-small');
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });
});
