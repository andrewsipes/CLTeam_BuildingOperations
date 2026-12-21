import React from 'react';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { Application } from './context';
import { PropertiesPage, ResidentsPage } from './pages';
import { ApiError } from './api';
import type { Role } from './types';
import type { Mock } from 'vitest';

const empty = { items: [], total: 0, pageSize: 25 };
const map = {
  floors: [{ id: 'floor', number: 1, name: 'Ground floor', version: '' }],
  units: [
    { id: 'unit', floorId: 'floor', number: '1A', area: 60, x: 0, y: 0, width: 90, height: 80, isCommonSpace: false, version: '' },
    { id: 'shared', floorId: 'floor', number: 'Storage', area: 20, x: 100, y: 0, width: 90, height: 80, isCommonSpace: true, version: '' },
  ],
  occupiedUnitIds: [], openWorkOrderUnitIds: [], unitStatuses: [],
};
const owners = [
  { id: 'one', unitId: 'shared', personId: 'first', personName: 'Synthetic owner one', from: '2025-01-01', until: null, version: 'AAAAAAAAAAE=' },
  { id: 'two', unitId: 'shared', personId: 'second', personName: 'Synthetic owner two', from: '2024-01-01', until: '2025-01-01', version: 'AAAAAAAAAAI=' },
];
function workspace(children: React.ReactNode, api: Mock, role: Role) {
  return render(<Application.Provider value={{
    api, profile: { id: 'account', personId: 'first', roles: [{ id: 'grant', role, buildingId: 'building' }] },
    buildings: [{ id: 'building', name: 'Synthetic building', address: 'Example', version: '' }],
    buildingId: 'building', revision: 0, unreadCount: 0, refresh: vi.fn(), download: vi.fn(),
  }}>{children}</Application.Provider>);
}
function fallback(path: string) {
  if (path === '/buildings/building/map') return map;
  if (path.startsWith('/buildings/building/people'))
    return { ...empty, items: [{ id: 'first', displayName: 'Synthetic owner one' }], total: 1 };
  return empty;
}

test('manager records an open-ended ownership using selected people and units', async () => {
  const api = vi.fn(async (path: string, method?: string) => method === 'POST' ? owners[0] : fallback(path));
  workspace(<ResidentsPage />, api, 'BuildingManager');
  const form = await screen.findByRole('form', { name: 'Record unit ownership' });
  await within(form).findByRole('option', { name: 'Synthetic owner one' });
  await within(form).findByRole('option', { name: '1A' });
  expect(within(form).getByLabelText('From')).toBeRequired();
  expect(within(form).getByLabelText('Until (optional, exclusive)')).not.toBeRequired();
  fireEvent.change(within(form).getByLabelText('Unit'), { target: { value: 'unit' } });
  fireEvent.change(within(form).getByLabelText('Owner'), { target: { value: 'first' } });
  fireEvent.change(within(form).getByLabelText('From'), { target: { value: '2026-01-01' } });
  fireEvent.click(within(form).getByRole('button', { name: 'Save' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/units/unit/owners', 'POST',
    { personId: 'first', from: '2026-01-01', until: null }));
  expect(await within(form).findByText('Completed successfully.')).toBeVisible();
});

test('ownership history includes shared units and co-owners and edits retain the version', async () => {
  const api = vi.fn(async (path: string, method?: string) => method === 'PUT' ? owners[1] :
    path.startsWith('/units/shared/owners') ? { ...empty, items: owners, total: 2 } : fallback(path));
  workspace(<PropertiesPage />, api, 'BuildingManager');
  const select = screen.getByLabelText('View history for unit');
  await within(select).findByRole('option', { name: 'Storage (shared)' });
  fireEvent.change(select, { target: { value: 'shared' } });
  expect(await screen.findByRole('heading', { name: 'Ownership records' })).toBeVisible();
  expect(await screen.findByRole('cell', { name: 'Synthetic owner one' })).toBeVisible();
  expect(screen.getByRole('cell', { name: 'Synthetic owner two' })).toBeVisible();
  expect(screen.getByRole('cell', { name: /Open-ended/ })).toBeVisible();
  expect(api.mock.calls.some(([path]) => path.startsWith('/units/shared/leases'))).toBe(false);
  fireEvent.click(screen.getAllByText('Change ownership dates')[1]);
  const form = screen.getByRole('form', { name: 'Ownership for Synthetic owner two' });
  fireEvent.change(within(form).getByLabelText('Updated until (optional, exclusive)'), { target: { value: '' } });
  fireEvent.click(within(form).getByRole('button', { name: 'Save' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/units/shared/owners/two', 'PUT',
    { from: '2024-01-01', until: null, version: 'AAAAAAAAAAI=' }));
});

test('ownership loading and failures are not presented as an empty history', async () => {
  const pending = Promise.withResolvers<never>();
  const load = vi.fn().mockReturnValueOnce(pending.promise).mockResolvedValue(empty);
  const api = vi.fn(async (path: string) => path.startsWith('/units/shared/owners') ? load() : fallback(path));
  workspace(<PropertiesPage />, api, 'BuildingManager');
  const select = screen.getByLabelText('View history for unit');
  await within(select).findByRole('option', { name: 'Storage (shared)' });
  fireEvent.change(select, { target: { value: 'shared' } });
  const history = screen.getByRole('heading', { name: 'Ownership records' }).parentElement!;
  expect(within(history).getByRole('status')).toHaveTextContent('Loading...');
  expect(within(history).queryByText('No records found.')).not.toBeInTheDocument();
  pending.reject(new ApiError(503, 'Ownership records unavailable.'));
  expect(await within(history).findByRole('alert')).toHaveTextContent('Ownership records unavailable.');
  expect(within(history).queryByText('No records found.')).not.toBeInTheDocument();
  fireEvent.change(select, { target: { value: '' } });
  fireEvent.change(select, { target: { value: 'shared' } });
  expect(await within(history).findByText('No records found.')).toBeVisible();
});

test('resident ownership history has no ownership mutation controls', async () => {
  const api = vi.fn(async (path: string) => path.startsWith('/units/shared/owners') ?
    { ...empty, items: [owners[0]], total: 1 } : fallback(path));
  workspace(<ResidentsPage />, api, 'Resident');
  await screen.findByRole('option', { name: 'Storage (shared)' });
  fireEvent.change(screen.getByLabelText('View history for unit'), { target: { value: 'shared' } });
  expect(await screen.findByRole('cell', { name: 'Synthetic owner one' })).toBeVisible();
  expect(screen.queryByText('Change ownership dates')).not.toBeInTheDocument();
  expect(screen.queryByRole('form', { name: 'Record unit ownership' })).not.toBeInTheDocument();
});

test('removed units stay out of active pickers but their history remains selectable without mutation controls', async () => {
  const removed = { ...map.units[1], deletedAt: '2026-12-01T10:00:00Z' };
  const api = vi.fn(async (path: string) => path.startsWith('/buildings/building/units?includeArchived=true') ?
    { ...empty, items: [removed], total: 1 } : path.startsWith('/units/shared/owners') ?
      { ...empty, items: owners, total: 2 } : path === '/buildings/building/map' ?
        { ...map, units: [map.units[0]] } : fallback(path));
  workspace(<PropertiesPage />, api, 'BuildingManager');
  const select = screen.getByLabelText('View history for unit');
  await within(select).findByRole('option', { name: '1A' });
  expect(within(select).queryByRole('option', { name: /Storage/ })).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('checkbox', { name: 'Include removed units in history' }));
  await within(select).findByRole('option', { name: 'Storage (shared) (removed; shared)' });
  fireEvent.change(select, { target: { value: 'shared' } });
  expect(await screen.findByRole('cell', { name: 'Synthetic owner one' })).toBeVisible();
  expect(screen.queryByText('Change ownership dates')).not.toBeInTheDocument();
  expect(screen.getByText(/Use Restore removed unit/)).toBeVisible();
});
