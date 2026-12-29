import React from 'react';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { Application } from './context';
import { BillingPage, StatementView } from './billing';
import { MaintenancePage, WorkOrderPage } from './maintenance';
import { ApiError } from './api';
import { Role, WorkOrder } from './types';
import type { Mock } from 'vitest';

beforeAll(() => {
  Object.defineProperty(HTMLDialogElement.prototype, 'showModal', {
    configurable: true, value: function(this: HTMLDialogElement) { this.setAttribute('open', ''); },
  });
  Object.defineProperty(HTMLDialogElement.prototype, 'close', {
    configurable: true, value: function(this: HTMLDialogElement) { this.removeAttribute('open'); },
  });
});
afterAll(() => {
  Reflect.deleteProperty(HTMLDialogElement.prototype, 'showModal');
  Reflect.deleteProperty(HTMLDialogElement.prototype, 'close');
});

const work: WorkOrder = {
  id: 'repair', version: 'AAAAAAAAAAE=', buildingId: 'building', unitId: 'unit', title: 'Synthetic leak',
  description: 'Repair the tap', status: 'Resolved', priority: 'Normal', dueAt: '2026-11-01T10:00:00Z',
  reportedBy: 'resident', technicianId: 'technician', slaBreached: false,
};
function workspace(children: React.ReactNode, api: Mock, role: Role, id = 'resident', refresh = vi.fn()) {
  return render(<Application.Provider value={{
    api, profile: { id, personId: 'person', roles: [{ id: 'grant', role, buildingId: 'building' }] },
    buildings: [{ id: 'building', name: 'Synthetic building', address: 'Example', version: '' }],
    buildingId: 'building', revision: 0, unreadCount: 0, refresh, download: vi.fn(),
  }}>{children}</Application.Provider>);
}
test('a failed optimistic public comment disappears without losing the draft, which can be retried', async () => {
  const pending = Promise.withResolvers<never>();
  const save = vi.fn().mockReturnValueOnce(pending.promise).mockResolvedValue({ id: 'saved' });
  const api = vi.fn(async (path: string) => {
    if (path.endsWith('/comments')) return save();
    if (path === '/work-orders/repair') return { workOrder: work, history: [], comments: [], attachments: [] };
    return { units: [], floors: [] };
  });
  const refresh = vi.fn();
  workspace(<WorkOrderPage id="repair" />, api, 'Resident', 'resident', refresh);
  const form = await screen.findByRole('form', { name: 'Add public comment' });
  const draft = within(form).getByLabelText('Comment (visible to the resident)');
  const message = 'The tap is still leaking.';
  fireEvent.change(draft, { target: { value: message } });
  fireEvent.click(within(form).getByRole('button', { name: 'Save' }));

  expect(await screen.findByText('Sending comment...')).toBeVisible();
  expect(screen.getByText(message, { selector: 'article p' })).toBeVisible();
  expect(draft).toBeDisabled();
  expect(screen.getByRole('button', { name: 'Refresh repair' })).toBeDisabled();
  fireEvent.submit(form);
  expect(save).toHaveBeenCalledTimes(1);
  pending.reject(new ApiError(403, 'Comment could not be saved.'));

  expect(await screen.findByRole('alert')).toHaveTextContent('Comment could not be saved.');
  expect(screen.queryByText(message, { selector: 'article p' })).not.toBeInTheDocument();
  expect(screen.getByText('No comments yet.')).toBeVisible();
  expect(draft).toHaveValue(message);
  expect(refresh).not.toHaveBeenCalled();

  fireEvent.click(within(form).getByRole('button', { name: 'Save' }));
  await screen.findByText('Completed successfully.');
  expect(api).toHaveBeenCalledWith('/work-orders/repair/comments', 'POST', { text: message });
  expect(save).toHaveBeenCalledTimes(2);
  expect(refresh).toHaveBeenCalledTimes(1);
});

test('repair details distinguish loading and API failure from missing history and attachments after retry', async () => {
  const pending = Promise.withResolvers<never>();
  const details = vi.fn().mockReturnValueOnce(pending.promise).mockResolvedValue({
    workOrder: work, history: [], comments: [], attachments: [],
  });
  const api = vi.fn(async (path: string) => path === '/work-orders/repair' ? details() : { units: [], floors: [] });
  function Repair() {
    const [revision, setRevision] = React.useState(0);
    return <Application.Provider value={{
      api, profile: { id: 'resident', personId: 'person', roles: [{ id: 'grant', role: 'Resident', buildingId: 'building' }] },
      buildings: [], buildingId: 'building', revision, unreadCount: 0, refresh: () => setRevision(n => n + 1), download: vi.fn(),
    }}><WorkOrderPage id="repair" /></Application.Provider>;
  }
  render(<Repair />);
  expect(screen.getByRole('status')).toHaveTextContent('Loading repair...');
  expect(screen.queryByText('No attachments yet.')).not.toBeInTheDocument();
  pending.reject(new ApiError(503, 'Repair unavailable.'));
  expect(await screen.findByRole('alert')).toHaveTextContent('Repair unavailable.');
  expect(screen.queryByText('No attachments yet.')).not.toBeInTheDocument();

  fireEvent.click(screen.getByRole('button', { name: 'Retry loading repair' }));
  expect(await screen.findByRole('heading', { name: work.title })).toBeVisible();
  expect(screen.getByText('No attachments yet.')).toBeVisible();
  expect(screen.getByText('No status history recorded.')).toBeVisible();
});

test('removed-unit repair history remains readable without assignment or reopening controls', async () => {
  const api = vi.fn(async (path: string) => path === '/work-orders/repair' ?
    { workOrder: { ...work, status: 'Closed' }, unitArchived: true, canReopen: false,
      assignedTechnician: null, reopenUntil: null, history: [{ status: 'Closed', at: work.dueAt }],
      comments: [], attachments: [] } : path.endsWith('/map') ? { units: [], floors: [] } :
      { items: [], total: 0, page: 1, pageSize: 25 });
  workspace(<WorkOrderPage id="repair" />, api, 'BuildingManager');
  expect(await screen.findByRole('heading', { name: work.title })).toBeVisible();
  expect(screen.getByText(/new work and assignments require restoring the original unit/)).toBeVisible();
  expect(screen.getByRole('heading', { name: 'Status history' })).toBeVisible();
  expect(screen.queryByRole('form', { name: 'Assign technician' })).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Reopen repair' })).not.toBeInTheDocument();
  expect(screen.queryByText(/A building manager can update its status/)).not.toBeInTheDocument();
});

test('a resident can close their resolved repair but never fetches staff notes', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path === '/work-orders/repair'
    ? { workOrder: work, history: [{ status: 'Resolved', at: work.dueAt }], comments: [], attachments: [],
      canReopen: true, reopenUntil: '2026-12-10T10:00:00Z' }
    : { units: [], floors: [] });
  workspace(<WorkOrderPage id="repair" />, api, 'Resident');
  expect(await screen.findByRole('heading', { name: 'Synthetic leak' })).toBeInTheDocument();
  expect(screen.queryByText('Private staff notes')).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.includes('internal-notes'))).toBe(false);
  expect(screen.getByRole('button', { name: 'Reopen repair' })).toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Confirm and close' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/work-orders/repair/transitions', 'POST',
    { status: 'Closed', version: 'AAAAAAAAAAE=' }));
});
test('a resident explicitly reopens their resolved repair and refreshes the saved state', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path === '/work-orders/repair'
    ? { workOrder: work, history: [], comments: [], attachments: [], canReopen: true, reopenUntil: '2026-12-10T10:00:00Z' }
    : { units: [], floors: [] });
  const refresh = vi.fn();
  workspace(<WorkOrderPage id="repair" />, api, 'Resident', 'resident', refresh);
  fireEvent.click(await screen.findByRole('button', { name: 'Reopen repair' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/work-orders/repair/transitions', 'POST',
    { status: 'InProgress', version: work.version }));
  await waitFor(() => expect(refresh).toHaveBeenCalledTimes(1));
});
test.each<Role>(['Administrator', 'BuildingManager'])('%s can explicitly reject a submitted repair', async role => {
  const api = vi.fn().mockImplementation(async (path: string) => path === '/work-orders/repair'
    ? { workOrder: { ...work, status: 'Submitted' }, history: [], comments: [], attachments: [], canReopen: false, reopenUntil: null }
    : path.includes('internal-notes') || path.includes('technicians') ? { items: [], total: 0 } : { units: [], floors: [] });
  workspace(<WorkOrderPage id="repair" />, api, role, 'staff');
  if (role === 'BuildingManager') {
    fireEvent.change(await screen.findByLabelText('Repair status'), { target: { value: 'Cancelled' } });
    fireEvent.click(screen.getByRole('button', { name: 'Update status' }));
  } else fireEvent.click(await screen.findByRole('button', { name: 'Reject repair' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/work-orders/repair/transitions', 'POST',
    { status: 'Cancelled', version: work.version }));
  expect(screen.queryByRole('button', { name: 'Confirm and close' })).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Reopen repair' })).not.toBeInTheDocument();
});
test.each<Role>(['Administrator', 'BuildingManager', 'Technician', 'Resident'])(
  '%s does not receive another residents confirmation buttons', async role => {
    const api = vi.fn().mockImplementation(async (path: string) => path === '/work-orders/repair'
      ? { workOrder: work, history: [], comments: [], attachments: [], canReopen: false, reopenUntil: '2026-12-10T10:00:00Z' }
      : path.includes('internal-notes') || path.includes('technicians') ? { items: [], total: 0 } : { units: [], floors: [] });
    workspace(<WorkOrderPage id="repair" />, api, role, role === 'Technician' ? 'technician' : 'other');
    await screen.findByRole('heading', { name: work.title });
    expect(screen.queryByRole('button', { name: 'Reject repair' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Confirm and close' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Reopen repair' })).not.toBeInTheDocument();
    expect(!!screen.queryByLabelText('Repair status')).toBe(role === 'BuildingManager');
  });
test.each([
  { from: 'OnHold', target: 'Resolved' }, { from: 'Closed', target: 'InProgress' }, { from: 'Cancelled', target: 'Submitted' },
] as const)('a building manager can change $from to $target from the top repair panel', async ({ from, target }) => {
  const api = vi.fn(async (path: string) => path === '/work-orders/repair'
    ? { workOrder: { ...work, status: from }, history: [], comments: [], attachments: [], canReopen: false }
    : path.endsWith('/map') ? { units: [], floors: [] } : { items: [], total: 0 });
  workspace(<WorkOrderPage id="repair" />, api, 'BuildingManager', 'manager');
  const panel = await screen.findByRole('region', { name: 'Repair management' });
  expect(panel.compareDocumentPosition(screen.getByRole('heading', { name: 'Status history' })) &
    Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  const status = within(panel).getByLabelText('Repair status');
  expect(status).toHaveValue(from);
  expect(within(panel).getByLabelText('Priority')).toBeVisible();
  expect(within(panel).getByRole('button', { name: 'Refresh repair' })).toBeVisible();
  fireEvent.change(status, { target: { value: target } });
  fireEvent.click(within(panel).getByRole('button', { name: 'Update status' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/work-orders/repair/transitions', 'POST',
    { status: target, version: work.version }));
});
test('manager status validation and conflicts retain the selection and never show success', async () => {
  const api = vi.fn(async (path: string, method?: string) => {
    if (method === 'POST') throw new ApiError(409, 'This repair changed. Refresh before trying again.');
    return path === '/work-orders/repair'
      ? { workOrder: { ...work, status: 'OnHold' }, history: [], comments: [], attachments: [] }
      : path.endsWith('/map') ? { units: [], floors: [] } : { items: [], total: 0 };
  });
  const refresh = vi.fn();
  workspace(<WorkOrderPage id="repair" />, api, 'BuildingManager', 'manager', refresh);
  const status = await screen.findByLabelText('Repair status');
  fireEvent.click(screen.getByRole('button', { name: 'Update status' }));
  expect(await screen.findByText('Choose a different repair status.')).toBeVisible();
  expect(api.mock.calls.filter(([, method]) => method === 'POST')).toHaveLength(0);
  fireEvent.change(status, { target: { value: 'Closed' } });
  fireEvent.click(screen.getByRole('button', { name: 'Update status' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('This repair changed.');
  expect(status).toHaveValue('Closed');
  expect(refresh).not.toHaveBeenCalled();
  expect(screen.queryByText('Completed successfully.')).not.toBeInTheDocument();
});
test('repair management disables competing changes and refresh during save and reloads the current values', async () => {
  const gate = Promise.withResolvers<void>();
  let current: WorkOrder = { ...work, status: 'Closed' };
  const api = vi.fn().mockImplementation(async (path: string, method?: string) => {
    if (method === 'PUT') {
      await gate.promise;
      current = { ...current, priority: 'Urgent', version: 'AAAAAAAAAAI=' };
      return current;
    }
    return path === '/work-orders/repair'
      ? { workOrder: current, history: [], comments: [], attachments: [] }
      : path.endsWith('/map') ? { units: [], floors: [] } : { items: [], total: 0 };
  });
  function Repair() {
    const [revision, setRevision] = React.useState(0);
    return <Application.Provider value={{
      api, profile: { id: 'manager', personId: 'person', roles: [{ id: 'grant', role: 'BuildingManager', buildingId: 'building' }] },
      buildings: [], buildingId: 'building', revision, unreadCount: 0, refresh: () => setRevision(n => n + 1), download: vi.fn(),
    }}><WorkOrderPage id="repair" /></Application.Provider>;
  }
  render(<Repair />);
  fireEvent.change(await screen.findByLabelText('Priority'), { target: { value: 'Urgent' } });
  fireEvent.click(screen.getByRole('button', { name: 'Change priority' }));
  expect(await screen.findByRole('button', { name: 'Working...' })).toBeDisabled();
  expect(screen.getByRole('button', { name: 'Refresh repair' })).toBeDisabled();
  expect(screen.getByRole('button', { name: 'Update status' })).toBeDisabled();
  expect(screen.getByLabelText('Repair status')).toBeDisabled();
  gate.resolve();
  await waitFor(() => expect(screen.getByLabelText('Priority')).toHaveValue('Urgent'));
  await waitFor(() => expect(screen.getByLabelText('Repair status')).toBeEnabled());
  expect(api).toHaveBeenCalledWith('/work-orders/repair/priority', 'PUT', { priority: 'Urgent', version: work.version });
  fireEvent.change(screen.getByLabelText('Repair status'), { target: { value: 'InProgress' } });
  fireEvent.click(screen.getByRole('button', { name: 'Update status' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/work-orders/repair/transitions', 'POST',
    { status: 'InProgress', version: 'AAAAAAAAAAI=' }));
});
test('the main Maintenance filter module keeps search, status, sorting and links to individual repairs', async () => {
  const api = vi.fn(async (path: string) => path === '/maintenance-categories' ? [] :
    { items: path.startsWith('/work-orders?') ? [work] : [], total: path.startsWith('/work-orders?') ? 1 : 0, page: 1, pageSize: 25 });
  workspace(<MaintenancePage />, api, 'Administrator', 'admin');
  const filters = screen.getByRole('region', { name: 'Find a repair' });
  fireEvent.change(within(filters).getByLabelText('Search repairs'), { target: { value: 'Synthetic leak' } });
  fireEvent.change(within(filters).getByLabelText('Status'), { target: { value: 'OnHold' } });
  await waitFor(() => expect(api.mock.calls.some(([path]) => {
    const url = new URL(path, 'http://localhost');
    return url.pathname === '/work-orders' && url.searchParams.get('status') === 'OnHold' &&
      url.searchParams.get('search') === 'Synthetic leak';
  })).toBe(true));
  expect(await screen.findByRole('link', { name: /Synthetic leak/ })).toHaveAttribute('href', '/work-orders/repair?buildingId=building');
  expect(within(filters).getByRole('button', { name: 'Refresh' })).toBeVisible();
});
test('expired reopening is unavailable and transition errors are displayed instead of reporting success', async () => {
  const api = vi.fn().mockImplementation(async (path: string, method?: string) => {
    if (method === 'POST') throw new Error('This repair changed. Refresh before trying again.');
    return path === '/work-orders/repair'
      ? { workOrder: work, history: [], comments: [], attachments: [], canReopen: false, reopenUntil: '2026-12-01T10:00:00Z' }
      : { units: [], floors: [] };
  });
  const refresh = vi.fn();
  workspace(<WorkOrderPage id="repair" />, api, 'Resident', 'resident', refresh);
  fireEvent.click(await screen.findByRole('button', { name: 'Confirm and close' }));
  expect(screen.queryByRole('button', { name: 'Reopen repair' })).not.toBeInTheDocument();
  expect(screen.getByText(/seven-day reopen window has ended/)).toBeInTheDocument();
  expect(await screen.findByRole('alert')).toHaveTextContent('This repair changed.');
  expect(screen.queryByText('Completed successfully.')).not.toBeInTheDocument();
  expect(refresh).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Refresh repair' }));
  expect(refresh).toHaveBeenCalledTimes(1);
});
test('a simulated payment retry reuses its key after an uncertain network failure', async () => {
  vi.spyOn(window.crypto, 'randomUUID').mockReturnValue('20000000-0000-0000-0000-000000000001');
  const detail = { statement: { id: 'statement', total: 100 }, paid: 0, lines: [{ description: 'Rent', amount: 100 }],
    adjustments: [], payments: [], adjustedTotal: 100, balance: 100, dueDate: '2026-12-31' };
  const api = vi.fn().mockResolvedValue(detail);
  api.mockImplementation(async (_path: string, method?: string) => {
    if (method === 'POST' && api.mock.calls.filter(([, verb]) => verb === 'POST').length === 1) throw new Error('Connection interrupted.');
    return detail;
  });
  workspace(<StatementView id="statement" />, api, 'Resident');
  const form = await screen.findByRole('form', { name: 'Record simulated payment' });
  fireEvent.submit(form);
  expect(await screen.findByRole('alert')).toHaveTextContent('Connection interrupted.');
  fireEvent.submit(form);
  await waitFor(() => expect(screen.getByText('Completed successfully.')).toBeInTheDocument());
  const posts = api.mock.calls.filter(([, verb]) => verb === 'POST');
  expect(posts).toHaveLength(2);
  expect(posts[0][2]).toEqual(posts[1][2]);
  expect(posts[1][2].amount).toBe(100);
  expect(posts[1][2]).not.toHaveProperty('paymentDate');
  expect(screen.queryByLabelText('Payment method')).not.toBeInTheDocument();
});

test('manager simulated payments require receipt fields and changed metadata starts a new retry', async () => {
  const detail = { statement: { id: 'statement', total: 100 }, paid: 0, lines: [], adjustments: [],
    payments: [{ id: 'legacy', amount: 1, paymentDate: null, method: null, reference: null, at: '2026-12-22T00:00:00Z' }],
    adjustedTotal: 100, balance: 100, dueDate: '2026-12-31' };
  const api = vi.fn().mockImplementation(async (_path: string, method?: string) => {
    if (method === 'POST') throw new Error('Connection interrupted.');
    return detail;
  });
  workspace(<StatementView id="statement" />, api, 'BuildingManager', 'manager');
  const form = await screen.findByRole('form', { name: 'Record simulated payment' });
  expect(screen.getByText(/Unknown payment date \(legacy\)/)).toBeInTheDocument();
  for (const label of ['Payment date', 'Payment method', 'Payment reference'])
    expect(screen.getByLabelText(label)).toBeRequired();
  fireEvent.change(screen.getByLabelText('Payment method'), { target: { value: 'Cash' } });
  fireEvent.change(screen.getByLabelText('Payment reference'), { target: { value: 'Receipt A' } });
  fireEvent.submit(form);
  await screen.findByRole('alert');
  fireEvent.submit(form);
  await waitFor(() => expect(api.mock.calls.filter(([, method]) => method === 'POST')).toHaveLength(2));
  const first = api.mock.calls.filter(([, method]) => method === 'POST');
  expect(first[0][2]).toEqual(first[1][2]);
  fireEvent.change(screen.getByLabelText('Payment reference'), { target: { value: 'Receipt B' } });
  await waitFor(() => expect(within(form).getByRole('button', { name: 'Simulate payment' })).toBeEnabled());
  fireEvent.submit(form);
  await waitFor(() => expect(api.mock.calls.filter(([, method]) => method === 'POST')).toHaveLength(3));
  const last = api.mock.calls.filter(([, method]) => method === 'POST')[2][2];
  expect(last.reference).toBe('Receipt B');
  expect(last.idempotencyKey).not.toBe(first[0][2].idempotencyKey);
});
test('repair submission preserves values, blocks duplicate writes, and focuses the first API error in form order', async () => {
  const pending = Promise.withResolvers<never>();
  const api = vi.fn().mockImplementation(async (path: string, method?: string) =>
    method === 'POST' ? pending.promise :
      path === '/maintenance-categories' ? [] :
        { items: path.includes('maintenance-units') ? [{ id: 'unit', number: '101' }] : [], total: 0, page: 1, pageSize: 25 });
  workspace(<MaintenancePage />, api, 'Resident');
  await screen.findByRole('option', { name: '101' });
  const unit = screen.getByLabelText('Unit or shared space');
  const title = screen.getByLabelText('Short title');
  fireEvent.change(unit, { target: { value: 'unit' } });
  fireEvent.change(title, { target: { value: '   ' } });
  fireEvent.change(screen.getByLabelText('What needs repair?'), { target: { value: 'The kitchen tap is leaking.' } });
  fireEvent.click(screen.getByRole('button', { name: 'Submit repair' }));
  await screen.findByText('Enter a repair title of 1–160 characters.');
  await waitFor(() => expect(title).toHaveFocus());
  expect(api.mock.calls.filter(([, method]) => method === 'POST')).toHaveLength(0);

  fireEvent.change(title, { target: { value: 'Kitchen tap' } });
  fireEvent.click(screen.getByRole('button', { name: 'Submit repair' }));
  expect(await screen.findByRole('button', { name: 'Working...' })).toBeDisabled();
  fireEvent.submit(screen.getByRole('form', { name: 'Report a repair' }));
  expect(api.mock.calls.filter(([, method]) => method === 'POST')).toHaveLength(1);
  pending.reject(new ApiError(400, 'Validation failed.', 'fixture-ref', {
    Title: ['Choose another title.'], '$.unitId': ['Choose a valid unit.'],
  }));
  await waitFor(() => expect(unit).toHaveFocus());
  expect(unit).toHaveAccessibleName('Unit or shared space');
  expect(unit).toHaveAccessibleDescription('Choose a valid unit.');
  expect(title).toHaveAttribute('aria-invalid', 'true');
  expect(title).toHaveAccessibleDescription('Choose another title.');
  expect(title).toHaveValue('Kitchen tap');
  expect(screen.queryByText('Completed successfully.')).not.toBeInTheDocument();
});

test('changing billing inputs invalidates a preview before statements can be issued', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('/preview')
    ? [{ unitId: 'unit', total: 100, lines: [{ description: 'Rent', amount: 100 }] }]
    : path.startsWith('/billing/filter-options') ? { units: [], meterUtilities: [], tariffUtilities: [] }
    : path === '/settings/catalog' ? [] : path.endsWith('/map') ? { units: [], floors: [] } : { items: [], total: 0, page: 1, pageSize: 25 });
  workspace(<BillingPage />, api, 'BuildingManager', 'manager');
  fireEvent.click(screen.getByRole('button', { name: 'Issue billing period' }));
  fireEvent.change(screen.getByLabelText('Period starts'), { target: { value: '2026-10-01' } });
  fireEvent.change(screen.getByLabelText('Period ends (exclusive)'), { target: { value: '2026-11-01' } });
  const due = screen.getByLabelText('Payment due date (optional override)');
  fireEvent.change(due, { target: { value: '2026-10-15' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Calculate billing preview' }));
  await waitFor(() => expect(due).toHaveFocus());
  expect(due).toHaveAccessibleDescription('The due date must be on or after the period end.');
  expect(api.mock.calls.some(([, method]) => method === 'POST')).toBe(false);
  fireEvent.change(due, { target: { value: '2026-11-15' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Calculate billing preview' }));
  expect(await screen.findByRole('button', { name: 'Confirm and issue statements' })).toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Edit billing inputs' }));
  fireEvent.change(screen.getByLabelText('Shared costs'), { target: { value: '50' } });
  expect(screen.queryByRole('button', { name: 'Confirm and issue statements' })).not.toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Issue statements' })).toBeDisabled();
});

test('billing uses configured terms, sends individual expenses, and requires a fresh preview after settings change', async () => {
  const api = vi.fn().mockImplementation(async (path: string, method?: string) =>
    path.startsWith('/billing/filter-options') ? { units: [], meterUtilities: [], tariffUtilities: [] } :
    path.endsWith('/billing-settings') ? { dueDays: method === 'PUT' ? 7 : 30, version: 'terms-version' } :
      path.endsWith('/preview') ? [{ unitId: 'unit', total: 110, dueDate: '2026-12-31', fingerprint: 'preview-key', lines: [] }] :
        path === '/settings/catalog' ? [] : path.endsWith('/map') ? { units: [], floors: [] } : { items: [], total: 0 });
  workspace(<BillingPage />, api, 'BuildingManager', 'manager');
  fireEvent.click(screen.getByRole('button', { name: 'Update payment terms' }));
  const terms = await screen.findByRole('form', { name: 'Update payment terms' });
  expect(within(terms).getByLabelText('Days after issue')).toHaveValue(30);
  fireEvent.click(screen.getByRole('button', { name: 'Close payment terms' }));
  fireEvent.click(screen.getByRole('button', { name: 'Issue billing period' }));
  fireEvent.change(screen.getByLabelText('Period starts'), { target: { value: '2026-10-01' } });
  fireEvent.change(screen.getByLabelText('Period ends (exclusive)'), { target: { value: '2026-11-01' } });
  expect(screen.getByLabelText('Payment due date (optional override)')).not.toBeRequired();
  fireEvent.click(screen.getByRole('button', { name: 'Add common expense' }));
  fireEvent.change(screen.getByLabelText('Expense 1 name'), { target: { value: 'Cleaning' } });
  fireEvent.change(screen.getByLabelText('Expense 1 amount'), { target: { value: '10' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Calculate billing preview' }));
  expect(await screen.findByText('Payment due: 2026-12-31')).toBeInTheDocument();
  expect(api).toHaveBeenCalledWith('/billing-runs/preview', 'POST', expect.objectContaining({
    dueDate: null, expenses: [{ name: 'Cleaning', amount: 10 }],
  }));
  fireEvent.click(screen.getByRole('button', { name: 'Minimize preview' }));
  fireEvent.click(screen.getByRole('button', { name: 'Update payment terms' }));
  const updatedTerms = await screen.findByRole('form', { name: 'Update payment terms' });
  fireEvent.change(within(updatedTerms).getByLabelText('Days after issue'), { target: { value: '7' } });
  fireEvent.submit(updatedTerms);
  await waitFor(() => expect(api).toHaveBeenCalledWith('/buildings/building/billing-settings', 'PUT',
    { dueDays: 7, version: 'terms-version' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Confirm and issue statements' })).not.toBeInTheDocument());
});

test('statement credits preserve issued amounts and adjustment retries retain the reason and key', async () => {
  const detail = { statement: { id: 'statement', total: 100 }, paid: 100,
    lines: [{ description: 'Rent', amount: 100 }], payments: [], adjustedTotal: 90, balance: -10, dueDate: '2026-12-31',
    adjustments: [{ id: 'credit', amount: -10, reason: 'Corrected charge', at: '2026-12-22T00:00:00Z' }] };
  let submissions = 0;
  const api = vi.fn().mockImplementation(async (_path: string, method?: string) => {
    if (method === 'POST' && submissions++ === 0) throw new Error('Connection interrupted.');
    return detail;
  });
  workspace(<StatementView id="statement" />, api, 'BuildingManager', 'manager');
  const form = await screen.findByRole('form', { name: 'Add statement adjustment' });
  expect(screen.getByText('Credit owed (not refunded)')).toBeInTheDocument();
  expect(screen.getByText(/Corrected charge/)).toBeInTheDocument();
  expect(screen.queryByRole('form', { name: 'Record simulated payment' })).not.toBeInTheDocument();
  fireEvent.change(within(form).getByLabelText('Adjustment amount'), { target: { value: '-1' } });
  fireEvent.change(within(form).getByLabelText('Adjustment reason'), { target: { value: 'Reasoned credit' } });
  fireEvent.submit(form);
  expect(await screen.findByRole('alert')).toHaveTextContent('Connection interrupted.');
  fireEvent.submit(form);
  await screen.findByText('Completed successfully.');
  const posts = api.mock.calls.filter(([, method]) => method === 'POST');
  expect(posts).toHaveLength(2);
  expect(posts[0][2]).toEqual(posts[1][2]);
  expect(posts[0][2]).toEqual(expect.objectContaining({ amount: -1, reason: 'Reasoned credit' }));
});
