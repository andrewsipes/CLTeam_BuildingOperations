import React, { useState } from 'react';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { Application, canVisit, permits, readsBuilding } from './context';
import { ApiError } from './api';
import { BillingPage, StatementView } from './billing';
import { availableTransitions, MaintenancePage, WorkOrderPage } from './maintenance';
import { AdministrationPage, AnnouncementsPage, BuildingMapPage, PropertiesPage, ResidentsPage, SettingsPage } from './pages';
import { BuildingMap, Profile, Role, WorkOrder, WorkStatus } from './types';

const profile = (role: Role): Profile => ({
  id: role, personId: 'person', roles: [{ id: 'grant', role, buildingId: role === 'Administrator' ? null : 'building' }],
});
const work: WorkOrder = {
  id: 'repair', version: 'version', buildingId: 'building', unitId: 'unit', title: 'Repair',
  description: 'Synthetic repair', status: 'Resolved', priority: 'Normal', dueAt: '2026-12-01',
  reportedBy: 'Resident', technicianId: 'Technician', slaBreached: false,
};
function workspace(children: React.ReactNode, api: import('vitest').Mock, role: Role, overrides: Partial<Profile> = {}) {
  function Workspace() {
    const [revision, setRevision] = useState(0);
    return <Application.Provider value={{
      api, profile: { ...profile(role), ...overrides }, buildings: [{ id: 'building', name: 'Synthetic building', address: 'Example', version: '' }],
      buildingId: 'building', revision, unreadCount: 0, refresh: () => setRevision(r => r + 1), download: vi.fn(),
    }}>{children}</Application.Provider>;
  }
  return render(<Workspace />);
}
  test('repair selector uses authorized units rather than every unit in the map', async () => {
    const api = vi.fn().mockImplementation(async (path: string) => path.startsWith('/buildings/building/maintenance-units')
      ? { items: [{ id: 'own', number: '101' }, { id: 'lobby', number: 'Lobby', isCommonSpace: true }], total: 2 }
      : path === '/maintenance-categories' ? [] : { items: [], total: 0 });
    workspace(<MaintenancePage />, api, 'Resident');
    const selector = await screen.findByLabelText('Unit or shared space');
    await waitFor(() => expect(within(selector).getAllByRole('option')).toHaveLength(3));
    expect(within(selector).getByRole('option', { name: 'Lobby (shared)' })).toBeInTheDocument();
    expect(api.mock.calls.some(([path]) => path.endsWith('/map'))).toBe(false);
    fireEvent.change(selector, { target: { value: 'lobby' } });
    fireEvent.change(screen.getByLabelText('Short title'), { target: { value: 'Lobby light' } });
    fireEvent.change(screen.getByLabelText('What needs repair?'), { target: { value: 'Light is out' } });
    fireEvent.submit(screen.getByRole('form', { name: 'Report a repair' }));
    await waitFor(() => expect(api).toHaveBeenCalledWith('/work-orders', 'POST', {
      unitId: 'lobby', title: 'Lobby light', description: 'Light is out', reportedBy: null, categoryId: null,
    }));
  });
  test('administrator can create a development login with a password field', async () => {
    const api = vi.fn().mockImplementation(async (path: string) => path.startsWith('/people')
      ? { items: [{ id: 'newperson', displayName: 'New person' }], total: 1 } : { items: [], total: 0 });
    workspace(<AdministrationPage />, api, 'Administrator', { localAccountsEnabled: true });
    const form = await screen.findByRole('form', { name: 'Create local login' });
    await within(form).findByRole('option', { name: 'New person' });
    fireEvent.change(within(form).getByLabelText('Person for local login'), { target: { value: 'newperson' } });
    fireEvent.change(within(form).getByLabelText('New username'), { target: { value: 'newuser' } });
    const secret = within(form).getByLabelText('New password');
    expect(secret).toHaveAttribute('type', 'password');
    fireEvent.change(secret, { target: { value: 'password' } });
    fireEvent.submit(form);
    await waitFor(() => expect(api).toHaveBeenCalledWith('/accounts/local', 'POST', {
      personId: 'newperson', userName: 'newuser', password: 'password',
    }));
  });
  test('manager can edit and cancel a lease using its current version', async () => {
    const lease = { id: 'lease', householdId: 'household', householdName: 'Household', unitId: 'unit',
      from: '2026-01-01', until: '2027-01-01', monthlyRent: 1000, version: 'lease-version', cancelled: false };
    const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('/map')
      ? { floors: [], units: [{ id: 'unit', number: '101' }], occupiedUnitIds: [], openWorkOrderUnitIds: [] }
      : path.includes('/units/unit/leases?') ? { items: [lease], total: 1 } : { items: [], total: 0 });
    workspace(<PropertiesPage />, api, 'BuildingManager');
    await screen.findAllByRole('option', { name: '101' });
    fireEvent.change(screen.getByLabelText('View history for unit'), { target: { value: 'unit' } });
    fireEvent.click(await screen.findByText('Change lease'));
    const form = await screen.findByRole('form', { name: 'Edit lease for Household' });
    fireEvent.change(within(form).getByLabelText('Updated lease end (exclusive)'), { target: { value: '2026-12-15' } });
    fireEvent.click(within(form).getByLabelText('Cancel lease'));
    fireEvent.submit(form);
    await waitFor(() => expect(api).toHaveBeenCalledWith('/leases/lease', 'PUT', {
      from: '2026-01-01', until: '2026-12-15', monthlyRent: 1000, cancelled: true, version: 'lease-version',
    }));
  });
  test('manager can edit and withdraw an announcement with a confirmed versioned request', async () => {
    const notice = { id: 'notice', buildingId: 'building', floorId: null, targetRole: 'Resident',
      title: 'Water notice', body: 'Original', publishAt: '2026-12-01T10:00:00Z', expiresAt: '2099-12-01T10:00:00Z',
      version: 'notice-version', published: true, expired: false };
    const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('/map') ? { units: [], floors: [] }
      : path.startsWith('/announcements?') ? { items: [notice], total: 1 } : {});
    const view = workspace(<AnnouncementsPage />, api, 'BuildingManager');
    fireEvent.click(await screen.findByText('Edit or withdraw announcement'));
    const form = await screen.findByRole('form', { name: 'Edit announcement Water notice' });
    fireEvent.change(within(form).getByLabelText('Updated announcement message'), { target: { value: 'Updated message' } });
    fireEvent.submit(form);
    await waitFor(() => expect(api).toHaveBeenCalledWith('/announcements/notice', 'PUT', expect.objectContaining({
      body: 'Updated message', targetRole: 'Resident', publishAt: notice.publishAt, version: 'notice-version',
    })));
    view.unmount();
    workspace(<AnnouncementsPage />, api, 'BuildingManager');
    fireEvent.click(await screen.findByText('Edit or withdraw announcement'));
    const removal = await screen.findByRole('form', { name: 'Withdraw announcement Water notice' });
    fireEvent.click(within(removal).getByLabelText('Confirm: Withdraw announcement Water notice'));
    fireEvent.submit(removal);
    await waitFor(() => expect(api).toHaveBeenCalledWith('/announcements/notice', 'DELETE', { version: 'notice-version' }));
  });
  test('editing an unpublished announcement preserves its floor when the options lookup fails', async () => {
    const notice = { id: 'notice', buildingId: 'building', floorId: 'floor', targetRole: null,
      title: 'Water notice', body: 'Original', publishAt: '2026-12-01T10:00:00Z', expiresAt: '2099-12-01T10:00:00Z',
      version: 'notice-version', published: false, expired: false };
    const api = vi.fn(async (path: string) => {
      if (path.endsWith('/map')) throw new ApiError(503, 'Floor options unavailable.');
      return path.startsWith('/announcements?') ? { items: [notice], total: 1 } : {};
    });
    workspace(<AnnouncementsPage />, api, 'BuildingManager');
    fireEvent.click(await screen.findByText('Edit or withdraw announcement'));
    const form = await screen.findByRole('form', { name: 'Edit announcement Water notice' });
    expect(await within(form).findByRole('alert')).toHaveTextContent('Floor options unavailable.');
    expect(within(form).getByLabelText('Updated floor audience')).toHaveValue('floor');
    fireEvent.submit(form);
    await waitFor(() => expect(api).toHaveBeenCalledWith('/announcements/notice', 'PUT', expect.objectContaining({
      floorId: 'floor',
    })));
  });

  test('manager can save meter retirement without deleting readings', async () => {
    const meter = { id: 'meter', serialNumber: 'Meter A', utility: 'water', unitId: null, version: 'meter-version' };
    const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('/map') ? { units: [], floors: [] }
      : path === '/settings/catalog' ? [{ id: 'utility', kind: 'UtilityType', name: 'water', enabled: true }]
        : path.startsWith('/meters?') ? { items: [meter], total: 1 } : { items: [], total: 0 });
    workspace(<BillingPage />, api, 'BuildingManager');
    fireEvent.click(await screen.findByRole('button', { name: 'Manage meter Meter A' }));
    const form = screen.getByRole('form', { name: 'Edit meter Meter A' });
    fireEvent.change(within(form).getByLabelText('Retirement date (optional)'), { target: { value: '2026-11-30' } });
    fireEvent.submit(form);
    await waitFor(() => expect(api).toHaveBeenCalledWith('/meters/meter', 'PUT', {
      serialNumber: 'Meter A', utility: 'water', unitId: null, retiredOn: '2026-11-30', version: 'meter-version',
    }));
  });
test('administrator is not an implicit manager, resident, or technician', () => {
  const admin = profile('Administrator');
  expect(permits(admin, 'Administrator')).toBe(true);
  for (const role of ['BuildingManager', 'Resident', 'Technician'] as Role[])
    expect(permits(admin, role, 'building')).toBe(false);
  expect(readsBuilding(admin, 'any-building')).toBe(true);
  expect(permits(profile('BuildingManager'), 'BuildingManager', 'other')).toBe(false);
});
test('page permissions exclude technician billing and resident audit even for direct routes', () => {
  expect(canVisit(profile('Technician'), 'billing', 'building')).toBe(false);
  expect(canVisit(profile('Technician'), 'residents', 'building')).toBe(false);
  expect(canVisit(profile('Resident'), 'audit', 'building')).toBe(false);
  expect(canVisit(profile('BuildingManager'), 'settings', 'building')).toBe(true);
  expect(canVisit(profile('BuildingManager'), 'administration', 'building')).toBe(false);
  expect(canVisit(profile('Administrator'), 'audit', '')).toBe(true);
});
test.each(['Resident', 'Technician'] as Role[])('%s cannot visit property management but retains the scoped map', role => {
  expect(canVisit(profile(role), 'properties', 'building')).toBe(false);
  expect(canVisit(profile(role), 'map', 'building')).toBe(true);
  expect(canVisit(profile(role), 'map', 'other')).toBe(false);
});
test('property management respects additive building-scoped roles', () => {
  expect(canVisit(profile('Administrator'), 'properties', 'other')).toBe(true);
  expect(canVisit(profile('BuildingManager'), 'properties', 'building')).toBe(true);
  expect(canVisit(profile('BuildingManager'), 'properties', 'other')).toBe(false);
  const mixed = { ...profile('Resident'), roles: [
    ...profile('Resident').roles, { id: 'manager-grant', role: 'BuildingManager' as Role, buildingId: 'other' },
  ] };
  expect(canVisit(mixed, 'properties', 'building')).toBe(false);
  expect(canVisit(mixed, 'properties', 'other')).toBe(true);
});
test('resident property component is blocked without fetching the management data', () => {
  const api = vi.fn();
  workspace(<PropertiesPage />, api, 'Resident');
  expect(screen.getByRole('alert')).toHaveTextContent('does not have access to property management');
  expect(api).not.toHaveBeenCalled();
});

test('Properties announces inventory loading before rendering the scoped floor map and table', async () => {
  const pending = Promise.withResolvers<BuildingMap>();
  workspace(<PropertiesPage />, vi.fn().mockReturnValue(pending.promise), 'BuildingManager');

  const inventory = within(screen.getByRole('region', { name: 'Property inventory' }));
  expect(inventory.getByRole('status')).toHaveTextContent('Loading property inventory...');
  expect(inventory.queryByRole('table')).not.toBeInTheDocument();
  expect(inventory.queryByText('No floors configured.')).not.toBeInTheDocument();

  pending.resolve({
    floors: [{ id: 'floor', name: 'First floor', number: 1, version: 'v1' }],
    units: [{ id: 'unit', buildingId: 'building', floorId: 'floor', number: '101', area: 70,
      x: 0, y: 0, width: 90, height: 90, isCommonSpace: false, version: 'v1' }],
    occupiedUnitIds: [], openWorkOrderUnitIds: [],
  });
  expect(await inventory.findByRole('img', { name: 'First floor unit layout' })).toBeVisible();
  expect(inventory.getByRole('cell', { name: '101' })).toBeVisible();
  expect(inventory.queryByRole('status')).not.toBeInTheDocument();
});

test('Properties distinguishes an inventory error from an empty result after retry', async () => {
  const retry = Promise.withResolvers<BuildingMap>();
  const api = vi.fn<() => Promise<BuildingMap>>()
    .mockRejectedValue(new ApiError(503, 'Inventory unavailable.', 'fixture-ref'));
  workspace(<PropertiesPage />, api, 'BuildingManager');

  const inventory = within(screen.getByRole('region', { name: 'Property inventory' }));
  expect(await inventory.findByRole('alert')).toHaveTextContent('Inventory unavailable.');
  expect(inventory.queryByText('No floors configured.')).not.toBeInTheDocument();

  api.mockReturnValue(retry.promise);
  fireEvent.click(inventory.getByRole('button', { name: 'Retry property inventory' }));
  expect(inventory.getByRole('status')).toHaveTextContent('Loading property inventory...');
  retry.resolve({ floors: [], units: [], occupiedUnitIds: [], openWorkOrderUnitIds: [] });

  expect(await inventory.findByText('No floors configured.')).toBeVisible();
  expect(inventory.queryByRole('alert')).not.toBeInTheDocument();
  expect(inventory.queryByRole('table')).not.toBeInTheDocument();
});

test('resident floor map is read-only and excludes the property inventory and lease controls', async () => {
  const api = vi.fn().mockResolvedValue({
    floors: [{ id: 'floor', number: 1, name: 'First floor' }],
    units: [{ id: 'unit', floorId: 'floor', number: '101', area: 70, x: 0, y: 0, width: 90, height: 90 }],
    occupiedUnitIds: null, openWorkOrderUnitIds: ['unit'],
  });
  workspace(<BuildingMapPage />, api, 'Resident');
  expect(await screen.findByRole('img', { name: 'First floor unit layout' })).toBeInTheDocument();
  expect(screen.getByText('101')).toBeInTheDocument();
  expect(screen.queryByRole('table')).not.toBeInTheDocument();
  expect(screen.queryByRole('form')).not.toBeInTheDocument();
  expect(screen.queryByLabelText('View leases for unit')).not.toBeInTheDocument();
});

test('the standalone floor map retries a failed scoped read without leaving the view', async () => {
  const retry = Promise.withResolvers<BuildingMap>();
  const api = vi.fn()
    .mockRejectedValueOnce(new ApiError(503, 'Floor map unavailable.'))
    .mockReturnValue(retry.promise);
  workspace(<BuildingMapPage />, api, 'Resident');
  expect(await screen.findByRole('alert')).toHaveTextContent('Floor map unavailable.');
  expect(screen.queryByText('No floors configured.')).not.toBeInTheDocument();

  fireEvent.click(screen.getByRole('button', { name: 'Retry loading floor map' }));
  expect(screen.getByRole('status')).toHaveTextContent('Loading floor map...');
  expect(api.mock.calls).toEqual([['/buildings/building/map'], ['/buildings/building/map']]);
  retry.resolve({ floors: [], units: [], occupiedUnitIds: null, openWorkOrderUnitIds: [] });
  expect(await screen.findByText('No floors configured.')).toBeVisible();
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
});

test('resident forms distinguish a completed empty lookup from a pending one', async () => {
  const people = Promise.withResolvers<{ items: []; total: 0 }>();
  const residents = Promise.withResolvers<{ items: []; total: 0 }>();
  const api = vi.fn().mockImplementation(async (path: string) => {
    if (path === '/buildings/building/people?page=1&pageSize=100') return people.promise;
    if (path === '/buildings/building/residents?page=1&pageSize=100') return residents.promise;
    if (path === '/buildings/building/map') return { floors: [], units: [], occupiedUnitIds: [], openWorkOrderUnitIds: [] };
    return { items: [], total: 0 };
  });
  workspace(<ResidentsPage />, api, 'BuildingManager', { localAccountsEnabled: true });

  const person = within(screen.getByLabelText('Person to update'));
  const localResident = within(screen.getByLabelText('Resident for local login'));
  expect(person.getByRole('option', { name: 'Choose a person' })).toBeVisible();
  expect(localResident.getByRole('option', { name: 'Choose a resident' })).toBeVisible();

  residents.resolve({ items: [], total: 0 });
  expect(await localResident.findByRole('option', { name: 'No residents available' })).toBeVisible();
  expect(person.queryByRole('option', { name: 'No people available' })).not.toBeInTheDocument();
  fireEvent.click(screen.getByText('Invite resident access (advanced Microsoft sign-in setup)'));
  expect(within(screen.getByLabelText('Resident to invite')).getByRole('option', { name: 'No residents available' })).toBeVisible();

  people.resolve({ items: [], total: 0 });
  expect(await person.findByRole('option', { name: 'No people available' })).toBeVisible();
});

test('work-order actions distinguish triage, assigned execution, hold, and resident confirmation', () => {
  expect(availableTransitions({ ...work, status: 'Assigned' }, true, false, false)).toEqual(['Cancelled']);
  expect(availableTransitions({ ...work, status: 'InProgress' }, true, false, false)).toEqual([]);
  expect(availableTransitions({ ...work, status: 'InProgress' }, false, true, false)).toEqual(['OnHold', 'Resolved']);
  expect(availableTransitions({ ...work, status: 'OnHold' }, false, true, false)).toEqual(['InProgress']);
  expect(availableTransitions(work, false, true, false)).toEqual([]);
  expect(availableTransitions(work, false, false, true)).toEqual(['Closed', 'InProgress']);
  expect(availableTransitions(work, false, false, true, false)).toEqual(['Closed']);
  expect(availableTransitions({ ...work, status: 'Triaged', technicianId: null }, true, false, false)).toEqual(['Cancelled']);
});
test('administrator sees private notes read-only and no comment, payment, or execution forms', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path === '/work-orders/repair'
    ? { workOrder: work, history: [], comments: [], attachments: [] }
    : path.includes('internal-notes') ? { items: [{ id: 'note', text: 'Private synthetic note', at: '2026-12-01' }], total: 1 }
      : path.includes('technicians') ? { items: [], total: 0 } : { floors: [], units: [] });
  workspace(<WorkOrderPage id="repair" />, api, 'Administrator');
  expect(await screen.findByText('Private synthetic note')).toBeInTheDocument();
  expect(screen.queryByRole('form', { name: 'Add private staff note' })).not.toBeInTheDocument();
  expect(screen.queryByRole('form', { name: 'Add public comment' })).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Confirm and close' })).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Reopen repair' })).not.toBeInTheDocument();
  expect(screen.queryByRole('form', { name: 'Attach a repair image' })).not.toBeInTheDocument();
});
test('saving an assignment displays its technician and Assigned status without a second handoff', async () => {
  let current = { ...work, status: 'Triaged' as WorkStatus, technicianId: null as string | null };
  const api = vi.fn().mockImplementation(async (path: string, method?: string, body?: { technicianId: string }) => {
    if (path.endsWith('/assignment') && method === 'PUT') {
      current = { ...current, technicianId: body!.technicianId, status: 'Assigned', version: 'assigned-version' };
      return current;
    }
    if (path === '/work-orders/repair') return {
      workOrder: current, assignedTechnician: current.technicianId
        ? { id: current.technicianId, displayName: 'Synthetic technician' } : null,
      history: [], comments: [], attachments: [],
    };
    if (path.includes('/technicians')) return { items: [{ id: 'Technician', displayName: 'Synthetic technician' }], total: 1 };
    if (path.endsWith('/map')) return { units: [], floors: [] };
    return { items: [], total: 0 };
  });
  workspace(<WorkOrderPage id="repair" />, api, 'BuildingManager');
  expect(await screen.findByText('Unassigned')).toBeInTheDocument();
  const selector = await screen.findByLabelText('Building technician');
  await within(selector).findByRole('option', { name: 'Synthetic technician' });
  fireEvent.change(selector, { target: { value: 'Technician' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Assign technician' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/work-orders/repair/assignment', 'PUT',
    { technicianId: 'Technician', version: work.version }));
  expect(await screen.findByText('Status: Assigned')).toBeInTheDocument();
  expect(screen.getByText('Synthetic technician', { selector: 'p' })).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Mark assigned' })).not.toBeInTheDocument();
  expect(api.mock.calls.some(([, method]) => method === 'POST')).toBe(false);
  expect(screen.queryByRole('button', { name: 'Start work' })).not.toBeInTheDocument();
});
test('an assigned technician can start, hold, resume and resolve while viewing attributed notes', async () => {
  let current = { ...work, status: 'Assigned' as WorkStatus };
  const api = vi.fn().mockImplementation(async (path: string, method?: string, body?: { status: WorkStatus }) => {
    if (path.endsWith('/transitions') && method === 'POST') {
      current = { ...current, status: body!.status, version: `${current.version}-next` };
      return current;
    }
    if (path === '/work-orders/repair') return {
      workOrder: current, assignedTechnician: { id: 'Technician', displayName: 'Synthetic technician' },
      history: [], comments: [{ id: 'comment', text: 'Public progress', authorName: 'Synthetic technician', at: work.dueAt }],
      attachments: [],
    };
    if (path.includes('/internal-notes')) return { items: [
      { id: 'note', text: 'Private findings', authorName: 'Synthetic technician', at: work.dueAt },
    ], total: 1 };
    return { units: [], floors: [] };
  });
  workspace(<WorkOrderPage id="repair" />, api, 'Technician');
  expect(await screen.findByText('Private findings')).toBeInTheDocument();
  expect(screen.getAllByText(/Synthetic technician/).length).toBeGreaterThanOrEqual(3);
  for (const [action, status] of [
    ['Start work', 'InProgress'], ['Put on hold', 'OnHold'], ['Resume work', 'InProgress'], ['Resolve repair', 'Resolved'],
  ] as const) {
    const version = current.version;
    fireEvent.click(await screen.findByRole('button', { name: action }));
    await waitFor(() => expect(api).toHaveBeenCalledWith('/work-orders/repair/transitions', 'POST', { status, version }));
    await waitFor(() => expect(screen.getByText(`Status: ${status === 'InProgress' ? 'In progress' : status === 'OnHold' ? 'On hold' : status}`)).toBeInTheDocument());
  }
  expect(screen.queryByRole('button', { name: 'Confirm and close' })).not.toBeInTheDocument();
  expect(screen.queryByRole('form', { name: 'Assign technician' })).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.includes('/technicians'))).toBe(false);
});
test('administrator cannot simulate payment through the UI', async () => {
  const api = vi.fn().mockResolvedValue({ statement: { id: 'statement', total: 100 }, paid: 0, lines: [] });
  workspace(<StatementView id="statement" />, api, 'Administrator');
  expect(await screen.findByText('Statement details')).toBeInTheDocument();
  expect(screen.queryByRole('form', { name: 'Record simulated payment' })).not.toBeInTheDocument();
});
test('manager configuration is read-only while administrator can manage catalogs', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('sla')
    ? [{ priority: 'Normal', hours: 72, autoCloseHours: 72 }]
    : [{ id: 'water', kind: 'UtilityType', name: 'water', enabled: true }]);
  workspace(<SettingsPage />, api, 'BuildingManager');
  expect(await screen.findByText(/Normal: 72 hours/)).toBeInTheDocument();
  expect(screen.queryByRole('form')).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Disable water' })).not.toBeInTheDocument();
});

test.each([
  {
    path: '/settings/sla', otherPath: '/settings/catalog',
    section: 'SLA policies (read only)', otherSection: 'Categories and utility types',
    loading: 'Loading SLA policies...', otherLoading: 'Loading categories and utility types...',
    retry: 'Retry SLA policies', empty: 'No SLA policies configured.',
    otherData: [{ id: 'water', kind: 'UtilityType', name: 'water', enabled: true }],
    otherText: 'UtilityType: water (Enabled)',
  },
  {
    path: '/settings/catalog', otherPath: '/settings/sla',
    section: 'Categories and utility types', otherSection: 'SLA policies (read only)',
    loading: 'Loading categories and utility types...', otherLoading: 'Loading SLA policies...',
    retry: 'Retry categories and utility types', empty: 'No categories or utility types configured.',
    otherData: [{ priority: 'Normal', hours: 72, autoCloseHours: 72 }],
    otherText: 'Normal: 72 hours; auto-close after 72 hours.',
  },
])('$section can retry independently without hiding the other Settings list', async ({
  path, otherPath, section, otherSection, loading, otherLoading, retry, empty, otherData, otherText,
}) => {
  const first = Promise.withResolvers<never>();
  const second = Promise.withResolvers<never[]>();
  const other = Promise.withResolvers<typeof otherData>();
  const load = vi.fn().mockReturnValueOnce(first.promise).mockReturnValueOnce(second.promise);
  const api = vi.fn((url: string) => url === path ? load() : other.promise);
  workspace(<SettingsPage />, api, 'BuildingManager');

  const list = within(screen.getByRole('region', { name: section }));
  const sibling = within(screen.getByRole('region', { name: otherSection }));
  expect(list.getByRole('status')).toHaveTextContent(loading);
  expect(sibling.getByRole('status')).toHaveTextContent(otherLoading);
  expect(list.queryByText(empty)).not.toBeInTheDocument();

  other.resolve(otherData);
  expect(await sibling.findByText(otherText)).toBeVisible();
  first.reject(new Error('Settings request failed.'));
  expect(await list.findByRole('alert')).toHaveTextContent('Settings request failed.');
  expect(sibling.queryByRole('alert')).not.toBeInTheDocument();
  expect(list.queryByText(empty)).not.toBeInTheDocument();

  fireEvent.click(list.getByRole('button', { name: retry }));
  expect(list.getByRole('status')).toHaveTextContent(loading);
  expect(sibling.getByText(otherText)).toBeVisible();
  second.resolve([]);

  expect(await list.findByText(empty)).toBeVisible();
  expect(list.queryByRole('alert')).not.toBeInTheDocument();
  expect(sibling.getByText(otherText)).toBeVisible();
  expect(api.mock.calls.filter(([url]) => url === path)).toHaveLength(2);
  expect(api.mock.calls.filter(([url]) => url === otherPath)).toHaveLength(1);
});

test('resident directory renders without manager mutation forms', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('/map') ? { units: [], floors: [] }
    : { items: [{ id: 'person', displayName: 'Own person' }], total: 1 });
  workspace(<ResidentsPage />, api, 'Resident');
  expect((await screen.findAllByText('Own person')).length).toBeGreaterThan(0);
  expect(screen.queryByRole('form')).not.toBeInTheDocument();
  expect(screen.getByLabelText('View history for unit')).toBeInTheDocument();
  expect(screen.queryByRole('region', { name: 'Existing leases' })).not.toBeInTheDocument();
  expect(screen.queryByRole('region', { name: 'Lease drafts' })).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.startsWith('/buildings/building/leases'))).toBe(false);
  expect(api.mock.calls.some(([path]) => path.startsWith('/buildings/building/lease-drafts'))).toBe(false);
});
test('manager saves a lease draft and can retry after an activation conflict', async () => {
  const root = '/buildings/building/lease-drafts';
  const draft = { id: 'draft', unitId: 'unit', unitNumber: '101', householdId: 'household',
    householdName: 'Synthetic household', from: '2035-01-01', until: '2035-02-01', monthlyRent: 825 };
  let saved = false;
  let attempts = 0;
  const api = vi.fn().mockImplementation(async (path: string, method?: string) => {
    if (path === root && method === 'POST') {
      saved = true;
      return draft;
    }
    if (path === `${root}/draft/activate` && method === 'POST') {
      if (++attempts === 1) throw new ApiError(409, 'The requested lease overlaps an existing lease.');
      saved = false;
      return draft;
    }
    if (path.startsWith(`${root}?`)) return { items: saved ? [draft] : [], total: saved ? 1 : 0 };
    if (path.startsWith('/buildings/building/households?')) return {
      items: [{ id: 'household', name: 'Synthetic household' }], total: 1,
    };
    if (path.endsWith('/map')) return { floors: [], units: [{ id: 'unit', number: '101', isCommonSpace: false }] };
    return { items: [], total: 0 };
  });
  workspace(<ResidentsPage />, api, 'BuildingManager');
  const form = screen.getByRole('form', { name: 'Draft a lease for an existing household' });
  await within(form).findByRole('option', { name: '101' });
  await within(form).findByRole('option', { name: 'Synthetic household' });
  fireEvent.change(within(form).getByLabelText('Residential unit'), { target: { value: 'unit' } });
  fireEvent.change(within(form).getByLabelText('Household to lease to'), { target: { value: 'household' } });
  fireEvent.change(within(form).getByLabelText('Lease start'), { target: { value: draft.from } });
  fireEvent.change(within(form).getByLabelText('Lease end (exclusive)'), { target: { value: draft.until } });
  fireEvent.change(within(form).getByLabelText('Monthly rent'), { target: { value: '825' } });
  fireEvent.submit(form);
  const section = screen.getByRole('region', { name: 'Lease drafts' });
  fireEvent.click(await within(section).findByText('Review draft for unit 101'));
  expect(api).toHaveBeenCalledWith(root, 'POST', {
    unitId: draft.unitId, householdId: draft.householdId, from: draft.from, until: draft.until, monthlyRent: draft.monthlyRent,
  });
  const activate = within(section).getByRole('button', { name: 'Activate lease' });
  fireEvent.click(activate);
  expect(await within(section).findByText('The requested lease overlaps an existing lease.')).toBeVisible();
  expect(within(section).getByText('Review draft for unit 101')).toBeInTheDocument();
  fireEvent.click(activate);
  await waitFor(() => expect(within(section).queryByText('Review draft for unit 101')).not.toBeInTheDocument());
  expect(within(section).getByText('Lease activated for unit 101.')).toBeVisible();
  expect(api).toHaveBeenCalledWith(`${root}/draft/activate`, 'POST');
});
test.each(['Administrator', 'BuildingManager'] as const)('%s sees existing leases beside resident names with scoped edit controls', async role => {
  const leases = [
    { id: 'existing', householdId: 'household', householdName: 'Existing household', unitId: 'unit', unitNumber: '101',
      residentNames: ['Synthetic resident', 'Synthetic co-resident'], from: '2026-12-03', until: '2099-01-03',
      monthlyRent: 1250, version: 'lease-version', cancelled: false },
    { id: 'cancelled', householdId: 'empty', householdName: 'Empty household', unitId: 'other', unitNumber: '102',
      residentNames: [], from: '2026-12-01', until: '2027-01-01', monthlyRent: 500, version: 'cancelled-version', cancelled: true },
  ];
  const api = vi.fn().mockImplementation(async (path: string) => path.includes('/buildings/building/leases?')
    ? { items: leases, total: leases.length, page: 1, pageSize: 25 }
    : path.endsWith('/map') ? { units: [], floors: [] } : { items: [], total: 0 });
  workspace(<ResidentsPage />, api, role);
  const section = screen.getByRole('region', { name: 'Existing leases' });
  const row = await within(section).findByRole('row', { name: /Synthetic resident, Synthetic co-resident/ });
  expect(within(row).getByText('Existing household')).toBeInTheDocument();
  expect(within(row).getByText('101')).toBeInTheDocument();
  expect(within(row).getByText('2026-12-03')).toBeInTheDocument();
  expect(within(row).getByText('2099-01-03')).toBeInTheDocument();
  expect(within(row).getByText('1,250.00')).toBeInTheDocument();
  expect(within(section).getByText('No household members recorded for this lease')).toBeInTheDocument();
  expect(within(section).getByText('Cancelled')).toBeInTheDocument();
  expect(within(section).queryAllByText('Change lease')).toHaveLength(role === 'BuildingManager' ? 2 : 0);
  if (role === 'Administrator') expect(within(section).queryByRole('form')).not.toBeInTheDocument();
});
test('resident can view own meter readings and submit a reading without accessing tariffs', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('/map') ? { units: [], floors: [] }
    : path.startsWith('/meters?') ? { items: [{ id: 'meter', serialNumber: 'Own water meter', utility: 'water', unitId: 'unit' }], total: 1 }
      : { items: [], total: 0 });
  workspace(<BillingPage />, api, 'Resident');
  fireEvent.click(await screen.findByRole('button', { name: 'View readings' }));
  const form = await screen.findByRole('form', { name: 'Record meter reading' });
  fireEvent.change(screen.getByLabelText('Reading date'), { target: { value: '2026-11-30' } });
  fireEvent.change(screen.getByLabelText('Cumulative reading'), { target: { value: '12' } });
  fireEvent.submit(form);
  await waitFor(() => expect(api).toHaveBeenCalledWith('/meters/meter/readings', 'POST', { date: '2026-11-30', value: 12 }));
  expect(api.mock.calls.some(([path]) => path.startsWith('/tariffs'))).toBe(false);
  expect(screen.queryByRole('form', { name: 'Add meter' })).not.toBeInTheDocument();
});
test('manager can edit floor and unit layouts through the scoped API', async () => {
  const api = vi.fn().mockResolvedValue({
    floors: [{ id: 'floor', number: 1, name: 'First floor' }],
    units: [{ id: 'unit', floorId: 'floor', number: '101', area: 70, x: 0, y: 0, width: 90, height: 90, isCommonSpace: false }],
    occupiedUnitIds: [], openWorkOrderUnitIds: [],
  });
  workspace(<PropertiesPage />, api, 'BuildingManager');
  await screen.findByRole('img', { name: 'First floor unit layout' });
  fireEvent.change(screen.getByLabelText('Floor to edit'), { target: { value: 'floor' } });
  fireEvent.change(screen.getByLabelText('Updated floor name'), { target: { value: 'Renamed floor' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Edit floor' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/buildings/building/floors/floor', 'PUT', { name: 'Renamed floor', number: 1 }));
  await screen.findByLabelText('Updated floor name');
  fireEvent.change(screen.getByLabelText('Unit to edit'), { target: { value: 'unit' } });
  fireEvent.change(await screen.findByLabelText('Updated map x'), { target: { value: '20' } });
  fireEvent.change(screen.getByLabelText('Updated unit type'), { target: { value: 'Apartment' } });
  fireEvent.change(screen.getByLabelText('Updated room count'), { target: { value: '2' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Edit unit and layout' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/buildings/building/units/unit', 'PUT', {
    floorId: 'floor', number: '101', type: 'Apartment', rooms: 2, area: 70, x: 20, y: 0, width: 90, height: 90, isCommonSpace: false,
  }));
  expect(screen.queryByRole('form', { name: 'Create building' })).not.toBeInTheDocument();
});
test('manager can create a scoped household and attach a person', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path === '/households'
    ? { id: 'new-household', name: 'New household' } : path.endsWith('/map') ? { floors: [], units: [] }
      : path.includes('/people?') ? { items: [{ id: 'person', displayName: 'Synthetic person' }], total: 1 } : { items: [], total: 0 });
  workspace(<ResidentsPage />, api, 'BuildingManager');
  fireEvent.change(screen.getByLabelText('New household name'), { target: { value: 'New household' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Create building household' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/households', 'POST', { buildingId: 'building', name: 'New household' }));
  await waitFor(() => expect(screen.getByLabelText('Household for member')).toHaveValue('new-household'));
  expect(screen.getAllByRole('option', { name: 'New household' })).toHaveLength(2);
  expect((await screen.findAllByRole('option', { name: 'Synthetic person' })).length).toBeGreaterThan(0);
  fireEvent.change(screen.getByLabelText('Household member'), { target: { value: 'person' } });
  fireEvent.change(screen.getByLabelText('Member from'), { target: { value: '2026-12-01' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Add household member' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/households/new-household/members', 'POST', {
    personId: 'person', from: '2026-12-01', until: null,
  }));
});

describe('named-user role editor', () => {
  beforeAll(() => {
    Object.defineProperty(HTMLDialogElement.prototype, 'showModal', {
      configurable: true, value: function (this: HTMLDialogElement) { this.setAttribute('open', ''); },
    });
    Object.defineProperty(HTMLDialogElement.prototype, 'close', {
      configurable: true, value: function (this: HTMLDialogElement) { this.removeAttribute('open'); },
    });
  });
  afterAll(() => {
    Reflect.deleteProperty(HTMLDialogElement.prototype, 'showModal');
    Reflect.deleteProperty(HTMLDialogElement.prototype, 'close');
  });
  function roleApi(failLoad = false) {
    let grants = [{ id: 'resident-grant', role: 'Resident', buildingId: 'building' as string | null, version: 'AAAAAAAAAAE=' }];
    let enabled = true;
    return vi.fn().mockImplementation(async (path: string, method?: string, body?: { role: string; buildingId: string | null; version?: string; enabled?: boolean }) => {
      if (path.startsWith('/people?')) return { items: [
        { id: 'resident-person', displayName: 'Test Resident' }, { id: 'person', displayName: 'Test Administrator' },
      ], total: 2 };
      if (path.startsWith('/accounts?')) return { items: [
        { id: 'resident-account', personId: 'resident-person', objectId: 'hidden-entra-reference', enabled, version: enabled ? 'AAAAAAAAAAE=' : 'AAAAAAAAAAI=' },
        { id: 'Administrator', personId: 'person', objectId: 'hidden-admin-reference', enabled: true, version: 'AAAAAAAAAAE=' },
      ], total: 2 };
      if (path === '/accounts/resident-account/status' && method === 'PUT' && body) { enabled = body.enabled === true; return {}; }
      if (path === '/accounts/Administrator/roles') return [{ id: 'admin-grant', role: 'Administrator', buildingId: null }];
      if (path === '/accounts/resident-account/roles') {
        if (failLoad) throw new Error('Assigned roles could not be loaded.');
        if (method === 'POST' && body) { grants = [...grants, { id: `${body.role}-grant`, ...body, version: 'AAAAAAAAAAE=' }]; return {}; }
        return grants;
      }
      if (method === 'PUT' && body) {
        grants = grants.map(grant => path.endsWith(`/${grant.id}`) ? { ...grant, ...body, version: 'AAAAAAAAAAI=' } : grant);
        return {};
      }
      if (method === 'DELETE') { grants = grants.filter(g => !path.endsWith(`/${g.id}`)); return {}; }
      throw new Error(`Unexpected request: ${path}`);
    });
  }
  test('Manage roles opens a named dialog, grants scoped/global access, revokes, and closes without displaying IDs', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const api = roleApi();
    workspace(<AdministrationPage />, api, 'Administrator');
    fireEvent.click(await screen.findByRole('button', { name: 'Manage roles for Test Resident' }));
    const dialog = screen.getByRole('dialog', { name: 'Manage roles for Test Resident' });
    expect(await within(dialog).findByText('Resident · Synthetic building')).toBeInTheDocument();
    expect(screen.queryByText('resident-account')).not.toBeInTheDocument();
    expect(screen.queryByText('hidden-entra-reference')).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Account ID')).not.toBeInTheDocument();
    fireEvent.change(within(dialog).getByLabelText('Role'), { target: { value: 'Technician' } });
    fireEvent.change(within(dialog).getByLabelText('Building'), { target: { value: 'building' } });
    fireEvent.submit(within(dialog).getByRole('form', { name: 'Grant Role' }));
    expect(await within(dialog).findByText('Technician · Synthetic building')).toBeInTheDocument();
    expect(api).toHaveBeenCalledWith('/accounts/resident-account/roles', 'POST', { role: 'Technician', buildingId: 'building' });
    fireEvent.change(within(dialog).getByLabelText('Role'), { target: { value: 'Administrator' } });
    expect(within(dialog).queryByLabelText('Building')).not.toBeInTheDocument();
    fireEvent.submit(within(dialog).getByRole('form', { name: 'Grant Role' }));
    expect(await within(dialog).findByText('Administrator · Global')).toBeInTheDocument();
    expect(api).toHaveBeenCalledWith('/accounts/resident-account/roles', 'POST', { role: 'Administrator', buildingId: null });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Revoke Technician for Synthetic building' }));
    await waitFor(() => expect(within(dialog).queryByText('Technician · Synthetic building')).not.toBeInTheDocument());
    expect(api).toHaveBeenCalledWith('/accounts/resident-account/roles/Technician-grant', 'DELETE');
    fireEvent(dialog, new Event('cancel'));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    fireEvent.click(await screen.findByRole('button', { name: 'Manage roles for Test Administrator' }));
    expect(await screen.findByRole('button', { name: 'Revoke Administrator for Global' })).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Close' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    vi.restoreAllMocks();
  });
  test('role lookup failures are visible in the dialog and are not represented as an empty role list', async () => {
    workspace(<AdministrationPage />, roleApi(true), 'Administrator');
    fireEvent.click(await screen.findByRole('button', { name: 'Manage roles for Test Resident' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Assigned roles could not be loaded.');
    expect(screen.queryByText('No roles assigned.')).not.toBeInTheDocument();
  });
  test('an administrator can select a user, view and change their existing role, then save it', async () => {
    const api = roleApi();
    workspace(<AdministrationPage />, api, 'Administrator');
    fireEvent.click(await screen.findByRole('button', { name: 'Manage roles for Test Resident' }));
    expect(screen.queryByLabelText('User to manage')).not.toBeInTheDocument();
    const dialog = screen.getByRole('dialog', { name: 'Manage roles for Test Resident' });
    fireEvent.click(await within(dialog).findByRole('button', { name: 'Edit Resident for Synthetic building' }));
    expect(within(dialog).getByLabelText('Assigned role')).toHaveValue('Resident');
    expect(within(dialog).getByLabelText('Assigned building')).toHaveValue('building');
    fireEvent.change(within(dialog).getByLabelText('Assigned role'), { target: { value: 'Technician' } });
    fireEvent.submit(within(dialog).getByRole('form', { name: 'Edit assigned role' }));
    expect(await within(dialog).findByText('Technician · Synthetic building')).toBeInTheDocument();
    expect(api).toHaveBeenCalledWith('/accounts/resident-account/roles/resident-grant', 'PUT',
      { role: 'Technician', buildingId: 'building', version: 'AAAAAAAAAAE=' });
    expect(within(dialog).queryByText('Resident · Synthetic building')).not.toBeInTheDocument();
    expect(within(dialog).getByRole('status')).toHaveTextContent('Role changes saved.');
  });
  test('administrator can disable and re-enable a listed account without removing roles, but not their own account', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const api = roleApi();
    workspace(<AdministrationPage />, api, 'Administrator');
    fireEvent.click(await screen.findByRole('button', { name: 'Disable account for Test Resident' }));
    expect(await screen.findByText("Test Resident's account is now disabled.")).toBeInTheDocument();
    expect(api).toHaveBeenCalledWith('/accounts/resident-account/status', 'PUT', { enabled: false, version: 'AAAAAAAAAAE=' });
    expect(await screen.findByRole('button', { name: 'Disable account for Test Administrator' })).toBeDisabled();
    fireEvent.click(await screen.findByRole('button', { name: 'Manage roles for Test Resident' }));
    expect(await screen.findByText('Resident · Synthetic building')).toBeInTheDocument();
    expect(screen.queryByRole('form', { name: 'Grant Role' })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Close' }));
    fireEvent.click(screen.getByRole('button', { name: 'Enable account for Test Resident' }));
    expect(await screen.findByText("Test Resident's account is now enabled.")).toBeInTheDocument();
    expect(api).toHaveBeenCalledWith('/accounts/resident-account/status', 'PUT', { enabled: true, version: 'AAAAAAAAAAI=' });
    expect(await screen.findByRole('button', { name: 'Disable account for Test Resident' })).toBeEnabled();
    vi.restoreAllMocks();
  });
  test('a cancelled disable does not write and a failed disable remains visible without claiming success', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    const original = roleApi();
    const api = vi.fn().mockImplementation((path: string, method?: string, body?: unknown) =>
      path.endsWith('/status') ? Promise.reject(new Error('Account status could not be saved.')) : original(path, method, body));
    workspace(<AdministrationPage />, api, 'Administrator');
    fireEvent.click(await screen.findByRole('button', { name: 'Disable account for Test Resident' }));
    expect(api).not.toHaveBeenCalledWith('/accounts/resident-account/status', 'PUT', expect.anything());
    confirm.mockReturnValue(true);
    fireEvent.click(screen.getByRole('button', { name: 'Disable account for Test Resident' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Account status could not be saved.');
    expect(screen.queryByText("Test Resident's account is now disabled.")).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Disable account for Test Resident' })).toBeEnabled();
    vi.restoreAllMocks();
  });
});
test('administrator can create and disable configuration without changing a catalog identity', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('sla') ? []
    : [{ id: 'water', kind: 'UtilityType', name: 'water', enabled: true }]);
  workspace(<SettingsPage />, api, 'Administrator');
  fireEvent.click(await screen.findByRole('button', { name: 'Disable water' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/settings/catalog/water', 'PUT', {
    kind: 'UtilityType', name: 'water', enabled: false,
  }));
  fireEvent.change(screen.getByLabelText('Configuration name'), { target: { value: 'plumbing' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Add category or utility type' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/settings/catalog', 'POST', {
    kind: 'Category', name: 'plumbing', enabled: true,
  }));
});

test('Settings focuses the SLA auto-close field when the API rejects it', async () => {
  const api = vi.fn(async (path: string, method?: string) => {
    if (method === 'PUT') throw new ApiError(400, 'Validation failed.', undefined, {
      AutoCloseHours: ['Enter a valid auto-close interval.'],
    });
    return path === '/settings/sla' ? [{ priority: 'Normal', hours: 72, autoCloseHours: 72 }] : [];
  });
  workspace(<SettingsPage />, api, 'Administrator');
  const form = within(await screen.findByRole('form', { name: 'Normal priority' }));
  const autoClose = form.getByRole('spinbutton', { name: 'Auto-close after resolution (hours)' });
  fireEvent.click(form.getByRole('button', { name: 'Save' }));

  await waitFor(() => expect(autoClose).toHaveFocus());
  expect(autoClose).toHaveAccessibleDescription('Enter a valid auto-close interval.');
});
