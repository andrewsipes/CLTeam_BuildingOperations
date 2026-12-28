import React from 'react';
import { act, fireEvent, render, screen, within } from '@testing-library/react';
import { Application } from './context';
import { ApiError } from './api';
import { UnitDetail } from './unit-detail';
import type { ReadResult } from './workspace-api';

const detail: ReadResult<'/buildings/building/units/a'> = {
  id: 'a', number: '101', type: 'Apartment', area: 45, rooms: 0, isCommonSpace: false,
  buildingName: 'Synthetic building', floorName: 'First floor', archived: false, occupancy: 'Occupied',
  operationalState: 'Normal', currentLease: { id: 'lease', from: '2026-01-01', until: '2027-01-01',
    monthlyRent: 0, deposit: 0, currency: 'RON' },
  permissions: { lease: true, meters: true, statements: true, history: true },
};
const empty = { items: [], total: 0, page: 1, pageSize: 5 };
function wrap(api: (path: string) => Promise<unknown>, id = 'a', buildingId = 'building', staff = false) {
  return <Application.Provider value={{
    api: async <T,>(path: string) => await api(path) as T,
    profile: { id: 'user', personId: 'person', roles: staff ? [{ id: 'grant', role: 'BuildingManager', buildingId }] : [] }, buildings: [], buildingId,
    revision: 0, unreadCount: 0, refresh: vi.fn(), download: vi.fn(),
  }}><UnitDetail id={id} /></Application.Provider>;
}
function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>(settle => { resolve = settle; });
  return { promise, resolve };
}
const region = (name: string) => within(screen.getByRole('region', { name }));

test('complete detail preserves zero values and independently renders all datasets', async () => {
  const api = vi.fn(async (path: string) => {
    if (path === '/buildings/building/units/a') return detail;
    if (path.includes('/work-orders?past=true')) return { ...empty, total: 1, items: [{ id: 'old', title: 'Repaired light', status: 'Resolved' }] };
    if (path.includes('/work-orders')) return { ...empty, total: 1, items: [{ id: 'work', title: 'Synthetic leak', status: 'Assigned', priority: 'Normal' }] };
    if (path.includes('/statements')) return { ...empty, total: 1, items: [{ id: 'bill', from: '2026-01-01', until: '2026-02-01',
      issuedAt: '2026-02-01T10:00:00Z', dueDate: '2026-02-15', total: 0, paid: 0, overdue: false }] };
    if (path.includes('/history')) return { ...empty, total: 1, items: [{ id: 'lease', kind: 'Lease', from: '2026-01-01', until: '2027-01-01', cancelled: false }] };
    if (path.startsWith('/meters/')) return { ...empty, total: 1, items: [{ id: 'reading', date: '2026-01-01', value: 0, correctionSequence: 1 }] };
    return { ...empty, total: 1, items: [{ id: 'meter', serialNumber: 'WATER-1', utility: 'Water', retiredOn: null,
      recentReadings: [{ id: 'reading', date: '2026-01-01', value: 0, corrected: true }] }] };
  });
  render(wrap(api));
  expect(screen.getByRole('status')).toHaveTextContent('Loading unit details');
  await screen.findByRole('heading', { name: 'Unit 101' });
  expect(screen.getByText('Rooms').nextElementSibling).toHaveTextContent('0');
  expect(region('Current lease').getByText('Monthly rent').nextElementSibling).toHaveTextContent('0 RON');
  expect(region('Current lease').getByText('Deposit').nextElementSibling).toHaveTextContent('0 RON');
  expect(region('Current lease').getByText('From').nextElementSibling).toHaveTextContent(/^2026-01-01$/);
  expect(region('Current lease').getByText('Until (exclusive)').nextElementSibling).toHaveTextContent(/^2027-01-01$/);
  expect(await region('Open work orders').findByRole('link', { name: 'Synthetic leak' })).toHaveAttribute('href', '/work-orders/work?buildingId=building');
  expect(await region('Past work orders').findByRole('link', { name: 'Repaired light' })).toBeVisible();
  expect(await region('Meters and recent readings').findByText(/: 0 \(corrected\)/)).toBeVisible();
  expect(region('Meters and recent readings').getByText('2026-01-01: 0 (corrected)')).toBeVisible();
  expect(region('Recent statements').getByRole('heading', { name: '2026-01-01 – 2026-02-01' })).toBeVisible();
  expect(region('Recent statements').getByText('Outstanding').nextElementSibling).toHaveTextContent('0.00');
  expect(region('Unit history').getByRole('heading', { name: 'Lease' })).toBeVisible();
  fireEvent.click(screen.getByRole('button', { name: 'Show all reading history' }));
  expect(await screen.findByRole('button', { name: 'Hide reading history' })).toHaveAttribute('aria-expanded', 'true');
  expect(api).toHaveBeenCalledWith('/meters/meter/readings?page=1&pageSize=5');
  expect(api.mock.calls.every(([path]) => !path.endsWith('/map'))).toBe(true);
});

test('restricted sections are explicit and make no private requests', async () => {
  const api = vi.fn(async (path: string) => path === '/buildings/building/units/a' ? {
    ...detail, occupancy: null, currentLease: null, permissions: { lease: false, meters: false, statements: false, history: false },
  } : empty);
  render(wrap(api));
  await screen.findByRole('heading', { name: 'Unit 101' });
  expect(screen.getByText('Occupancy').nextElementSibling).toHaveTextContent('Not shared');
  for (const name of ['Current lease', 'Meters and recent readings', 'Recent statements', 'Unit history'])
    expect(region(name).getByText(/restricted/)).toBeVisible();
  expect(api.mock.calls).toHaveLength(3);
  expect(screen.queryByRole('region', { name: 'Occupancy history by date' })).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => /\/(meters|statements|history)/.test(path))).toBe(false);
});

test('staff can retry a failed roster, resubmit the same date, and look up an empty date', async () => {
  const first = deferred<typeof empty>();
  const lookupPath = '/buildings/building/units/a/occupancy-history?on=2026-03-01&page=1&pageSize=25';
  const lookup = vi.fn().mockRejectedValueOnce(new Error('Roster unavailable'))
    .mockResolvedValueOnce({ ...empty, total: 2, items: [
      { id: 'occupant', displayName: 'Synthetic occupant', isOccupant: true, isOwner: true },
      { id: 'owner', displayName: 'Synthetic owner', isOccupant: false, isOwner: true },
    ] })
    .mockResolvedValueOnce({ ...empty, total: 1, items: [
      { id: 'owner', displayName: 'Synthetic owner', isOccupant: false, isOwner: true },
    ] });
  const api = vi.fn(async (path: string) => path === '/buildings/building/units/a' ? detail :
    path === lookupPath ? lookup() : path.includes('/occupancy-history?') ? first.promise : empty);
  render(wrap(api, 'a', 'building', true));
  const roster = await screen.findByRole('region', { name: 'Occupancy history by date' });
  const controls = within(roster);
  expect(api.mock.calls.some(([path]) => path.includes('occupancy-history'))).toBe(false);
  fireEvent.change(controls.getByLabelText('Date to look up'), { target: { value: '2026-03-01' } });
  fireEvent.click(controls.getByRole('button', { name: 'Look up date' }));
  expect(await controls.findByRole('alert')).toHaveTextContent('Roster unavailable');
  fireEvent.click(controls.getByRole('button', { name: 'Retry loading records' }));
  expect(await controls.findByRole('row', { name: 'Synthetic occupant Household occupant, Owner' })).toBeVisible();
  expect(controls.getByRole('row', { name: 'Synthetic owner Owner' })).toBeVisible();

  fireEvent.click(controls.getByRole('button', { name: 'Look up date' }));
  expect(controls.queryByText('Synthetic occupant')).not.toBeInTheDocument();
  expect(await controls.findByRole('row', { name: 'Synthetic owner Owner' })).toBeVisible();
  expect(lookup).toHaveBeenCalledTimes(3);

  fireEvent.change(controls.getByLabelText('Date to look up'), { target: { value: '2026-03-02' } });
  fireEvent.click(controls.getByRole('button', { name: 'Look up date' }));
  const status = controls.getByRole('status');
  expect(status).toHaveTextContent('Loading');
  expect(controls.queryByText('Synthetic owner')).not.toBeInTheDocument();
  await act(async () => first.resolve(empty));
  expect(await controls.findByText('No records found.')).toBeVisible();
  expect(controls.getByRole('status')).toBe(status);
  expect(status).toHaveTextContent('0 records');
});

test('roster paging keeps focus and announces a page change without showing stale rows', async () => {
  const pageTwo = deferred<typeof empty>();
  const api = vi.fn(async (path: string) => {
    if (path === '/buildings/building/units/a') return detail;
    if (!path.includes('/occupancy-history?')) return empty;
    if (path.includes('&page=2&')) return pageTwo.promise;
    return { ...empty, total: 26, pageSize: 25, items: [
      { id: 'first', displayName: 'First page occupant', isOccupant: true, isOwner: false },
    ] };
  });
  render(wrap(api, 'a', 'building', true));
  const controls = within(await screen.findByRole('region', { name: 'Occupancy history by date' }));
  fireEvent.change(controls.getByLabelText('Date to look up'), { target: { value: '2026-03-01' } });
  fireEvent.click(controls.getByRole('button', { name: 'Look up date' }));
  const status = controls.getByRole('status');
  await controls.findByText('First page occupant');
  expect(status).toHaveTextContent('Page 1 · 26 records');
  const next = controls.getByRole('button', { name: 'Next' });
  next.focus();
  fireEvent.click(next);
  expect(controls.getByRole('status')).toBe(status);
  expect(status).toHaveTextContent('Loading');
  expect(next).toHaveFocus();
  expect(next).toHaveAttribute('aria-disabled', 'true');
  fireEvent.click(next);
  expect(api.mock.calls.filter(([path]) => path.includes('/occupancy-history?'))).toHaveLength(2);
  expect(controls.queryByText('First page occupant')).not.toBeInTheDocument();

  await act(async () => pageTwo.resolve({ ...empty, total: 26, page: 2, pageSize: 25 }));
  expect(next).toHaveFocus();
  expect(next).toHaveAttribute('aria-disabled', 'true');
  expect(status).toHaveTextContent('Page 2 · 26 records');
  const previous = controls.getByRole('button', { name: 'Previous' });
  previous.focus();
  fireEvent.click(previous);
  await controls.findByText('First page occupant');
  expect(previous).toHaveFocus();
  expect(previous).toHaveAttribute('aria-disabled', 'true');
  expect(status).toHaveTextContent('Page 1 · 26 records');
});

test('optional sections have independent loading, failure, retry and empty states', async () => {
  const meters = deferred<typeof empty>();
  let failed = false;
  const api = vi.fn(async (path: string) => {
    if (path === '/buildings/building/units/a') return detail;
    if (path.includes('/meters')) return meters.promise;
    if (path.includes('/statements') && !failed) { failed = true; throw new Error('Statement service unavailable'); }
    return empty;
  });
  render(wrap(api));
  await screen.findByRole('heading', { name: 'Unit 101' });
  expect(region('Meters and recent readings').getByRole('status')).toBeVisible();
  expect(await region('Open work orders').findByText('No records found.')).toBeVisible();
  expect(await region('Recent statements').findByRole('alert')).toHaveTextContent('Statement service unavailable');
  fireEvent.click(region('Recent statements').getByRole('button', { name: 'Retry loading records' }));
  expect(await region('Recent statements').findByText('No records found.')).toBeVisible();
  await act(async () => meters.resolve(empty));
  expect(region('Meters and recent readings').getByText('No records found.')).toBeVisible();
});

test('new scope clears private data and ignores a late previous-unit response', async () => {
  const old = deferred<typeof detail>();
  const api = vi.fn(async (path: string) => path === '/buildings/building/units/a' ? old.promise :
    path === '/buildings/other/units/b' ? { ...detail, id: 'b', number: '202', currentLease: null } : empty);
  const view = render(wrap(api));
  view.rerender(wrap(api, 'b', 'other'));
  await screen.findByRole('heading', { name: 'Unit 202' });
  await act(async () => old.resolve(detail));
  expect(screen.queryByRole('heading', { name: 'Unit 101' })).not.toBeInTheDocument();
  expect(region('Current lease').getByText('No current lease.')).toBeVisible();
  expect(screen.getByRole('link', { name: 'Back to floor map' })).toHaveAttribute('href', '/map?buildingId=other');
});

test.each([403, 404] as const)('detail %i is not misrepresented as an empty unit', async status => {
  const api = vi.fn().mockRejectedValue(new ApiError(status, 'Unavailable'));
  render(wrap(api));
  await screen.findByRole('heading', { name: new RegExp(String(status)) });
  expect(screen.queryByRole('region', { name: 'Current lease' })).not.toBeInTheDocument();
  expect(api).toHaveBeenCalledTimes(1);
});

test('summary failure retries, and archived common areas do not invent lease or occupancy', async () => {
  const api = vi.fn().mockRejectedValueOnce(new Error('Summary unavailable')).mockImplementation(async (path: string) =>
    path === '/buildings/building/units/a' ? { ...detail, archived: true, isCommonSpace: true, occupancy: null, currentLease: null } : empty);
  render(wrap(api));
  expect(await screen.findByRole('alert')).toHaveTextContent('Summary unavailable');
  fireEvent.click(screen.getByRole('button', { name: 'Retry unit details' }));
  await screen.findByRole('heading', { name: 'Common area 101' });
  expect(screen.getByText(/Archived unit/)).toBeVisible();
  expect(screen.getByText('Occupancy').nextElementSibling).toHaveTextContent('Not applicable');
  expect(region('Current lease').getByText('Not applicable to a common area.')).toBeVisible();
});
