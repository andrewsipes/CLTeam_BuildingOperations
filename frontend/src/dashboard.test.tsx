import React from 'react';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { Application } from './context';
import { DashboardPage } from './dashboard';
import { Profile, Role, WorkOrder } from './types';
import { managerDashboard, platformDashboard, residentDashboard } from './test/dashboard-data';

const grant = (role: Role, buildingId = 'building') => ({
  id: `${role}-${buildingId}`, role, buildingId: role === 'Administrator' ? null : buildingId,
});
const repair = (id: string, changes: Partial<WorkOrder> = {}): WorkOrder => ({
  id, version: 'v1', buildingId: 'building', unitId: 'unit', title: id, description: '',
  status: 'Assigned', priority: 'Normal', dueAt: '2026-12-04T10:00:00Z',
  reportedBy: 'user', technicianId: 'user', slaBreached: false, ...changes,
});
function setup(roles: Profile['roles'], work: WorkOrder[] = []) {
  const api = vi.fn().mockImplementation(async (path: string) => {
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
    };
    return { items: [], total: 0 };
  });
  const refresh = vi.fn();
  function View({ buildingId = 'building', revision = 0 }: { buildingId?: string; revision?: number }) {
    return <Application.Provider value={{
      api, profile: { id: 'user', personId: 'person', roles }, buildingId, revision, refresh,
      buildings: [{ id: 'building', name: 'Example building', address: 'Example', version: 'v1' }],
      download: vi.fn(), unreadCount: 3,
    }}><DashboardPage /></Application.Provider>;
  }
  return { ...render(<View />), api, refresh, View };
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
  expect(api.mock.calls.every(([path]) => /^\/(dashboard|work-orders|announcements|notifications)/.test(path))).toBe(true);
});
test('technician queue filters assigned unfinished work by due today and overdue', async () => {
  const repairId = '00000000-0000-4000-8000-000000000002';
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(new Date(2026, 11, 4, 12));
  try {
    setup([grant('Technician')], [
      repair('Due today', { dueAt: new Date(2026, 11, 4, 16).toISOString() }),
      repair(repairId, { title: 'Late work', dueAt: new Date(2026, 11, 3, 10).toISOString() }),
      repair('Unassigned to me', { technicianId: 'other' }), repair('Resolved work', { status: 'Resolved' }),
    ]);
    expect(await screen.findByRole('link', { name: 'Late work' })).toHaveAttribute('href', `/work-orders/${repairId}?buildingId=building`);
    expect(screen.getByRole('link', { name: 'Open floor map' })).toHaveAttribute('href', '/map?buildingId=building');
    const filter = screen.getByLabelText('Queue filter');
    fireEvent.change(filter, { target: { value: 'today' } });
    expect(screen.getByRole('link', { name: 'Due today' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Late work' })).not.toBeInTheDocument();
    fireEvent.change(filter, { target: { value: 'overdue' } });
    expect(screen.getByRole('link', { name: 'Late work' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Due today' })).not.toBeInTheDocument();
    expect(screen.queryByText('Unassigned to me')).not.toBeInTheDocument();
    expect(screen.queryByText('Resolved work')).not.toBeInTheDocument();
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
  rerender(<View buildingId="other" />);
  expect(screen.getByRole('region', { name: 'Building manager dashboard' })).toBeInTheDocument();
  expect(screen.queryByRole('region', { name: 'Resident home' })).not.toBeInTheDocument();
  expect(screen.queryByRole('link', { name: 'Personal request' })).not.toBeInTheDocument();
  await waitFor(() => expect(api).toHaveBeenCalledWith('/dashboard/manager?buildingId=other'));
  rerender(<View buildingId="unassigned" />);
  expect(screen.getByText(/No dashboard role applies/)).toBeInTheDocument();
  expect(screen.queryByRole('region', { name: 'Building manager dashboard' })).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.includes('buildingId=unassigned'))).toBe(false);
});
test('multiple roles in one building receive separate personal and operational sections', async () => {
  setup([grant('BuildingManager'), grant('Technician')], [
    repair('My work'), repair('Other work', { technicianId: 'other', unitId: 'other-unit' }),
  ]);
  const manager = screen.getByRole('region', { name: 'Building manager dashboard' });
  const technician = screen.getByRole('region', { name: 'My queue' });
  await within(manager).findByRole('link', { name: 'Other work' });
  await within(technician).findByRole('link', { name: 'My work' });
  expect(within(technician).queryByRole('link', { name: 'Other work' })).not.toBeInTheDocument();
  const map = await within(technician).findByRole('img', { name: 'First floor unit layout' });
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
  rerender(<View buildingId="other" />);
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
    fireEvent.change(screen.getByLabelText('Queue filter'), { target: { value: 'today' } });
    expect(screen.getByRole('link', { name: 'Held urgent repair' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Normal held repair' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Assigned urgent repair' })).not.toBeInTheDocument();
    expect(screen.getByRole('option', { name: 'All assigned (3)' })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: 'Overdue (2)' })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: 'Due today (2)' })).toBeInTheDocument();
    expect(screen.getByText('Unit 101 · First floor')).toBeInTheDocument();
  } finally { vi.useRealTimers(); }
});
test('technician can reach every assigned request and a new search resets pagination', async () => {
  setup([grant('Technician')], Array.from({ length: 12 }, (_, i) => repair(`Repair ${i + 1}`)));
  await screen.findByRole('link', { name: 'Repair 1' });
  expect(screen.queryByRole('link', { name: 'Repair 11' })).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Next' }));
  expect(screen.getByRole('link', { name: 'Repair 11' })).toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'Repair 12' })).toBeInTheDocument();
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
  fireEvent.change(screen.getByLabelText('Queue priority'), { target: { value: 'Urgent' } });
  const previous = api.getMockImplementation()!;
  api.mockImplementation((path: string) => path.startsWith('/work-orders?buildingId=other')
    ? Promise.resolve({ items: [repair('New assignment', { buildingId: 'other' })], total: 1 }) : previous(path));
  rerender(<View buildingId="other" />);
  expect(screen.queryByRole('link', { name: 'Old assignment' })).not.toBeInTheDocument();
  await screen.findByRole('link', { name: 'New assignment' });
  expect(screen.getByLabelText('Queue priority')).toHaveValue('');
  rerender(<View buildingId="unassigned" />);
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
