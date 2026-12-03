import React from 'react';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { Application } from './context';
import { BillingPage, StatementView } from './billing';
import { WorkOrderPage } from './maintenance';
import { Role, WorkOrder } from './types';

const work: WorkOrder = {
  id: 'repair', version: 'AAAAAAAAAAE=', buildingId: 'building', unitId: 'unit', title: 'Synthetic leak',
  description: 'Repair the tap', status: 'Resolved', priority: 'Normal', dueAt: '2026-11-01T10:00:00Z',
  reportedBy: 'resident', technicianId: 'technician', slaBreached: false,
};
function workspace(children: React.ReactNode, api: jest.Mock, role: Role, id = 'resident', refresh = jest.fn()) {
  return render(<Application.Provider value={{
    api, profile: { id, personId: 'person', roles: [{ id: 'grant', role, buildingId: 'building' }] },
    buildings: [{ id: 'building', name: 'Synthetic building', address: 'Example', version: '' }],
    buildingId: 'building', revision: 0, refresh, download: jest.fn(),
  }}>{children}</Application.Provider>);
}
test('a resident can close their resolved repair but never fetches staff notes', async () => {
  const api = jest.fn().mockImplementation(async (path: string) => path === '/work-orders/repair'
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
  const api = jest.fn().mockImplementation(async (path: string) => path === '/work-orders/repair'
    ? { workOrder: work, history: [], comments: [], attachments: [], canReopen: true, reopenUntil: '2026-12-10T10:00:00Z' }
    : { units: [], floors: [] });
  const refresh = jest.fn();
  workspace(<WorkOrderPage id="repair" />, api, 'Resident', 'resident', refresh);
  fireEvent.click(await screen.findByRole('button', { name: 'Reopen repair' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/work-orders/repair/transitions', 'POST',
    { status: 'InProgress', version: work.version }));
  await waitFor(() => expect(refresh).toHaveBeenCalledTimes(1));
});
test.each<Role>(['Administrator', 'BuildingManager'])('%s can explicitly reject a submitted repair', async role => {
  const api = jest.fn().mockImplementation(async (path: string) => path === '/work-orders/repair'
    ? { workOrder: { ...work, status: 'Submitted' }, history: [], comments: [], attachments: [], canReopen: false, reopenUntil: null }
    : path.includes('internal-notes') || path.includes('technicians') ? { items: [], total: 0 } : { units: [], floors: [] });
  workspace(<WorkOrderPage id="repair" />, api, role, 'staff');
  fireEvent.click(await screen.findByRole('button', { name: 'Reject repair' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/work-orders/repair/transitions', 'POST',
    { status: 'Cancelled', version: work.version }));
  expect(screen.queryByRole('button', { name: 'Confirm and close' })).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Reopen repair' })).not.toBeInTheDocument();
});
test.each<Role>(['Administrator', 'BuildingManager', 'Technician', 'Resident'])(
  '%s cannot confirm or reopen another residents repair', async role => {
    const api = jest.fn().mockImplementation(async (path: string) => path === '/work-orders/repair'
      ? { workOrder: work, history: [], comments: [], attachments: [], canReopen: false, reopenUntil: '2026-12-10T10:00:00Z' }
      : path.includes('internal-notes') || path.includes('technicians') ? { items: [], total: 0 } : { units: [], floors: [] });
    workspace(<WorkOrderPage id="repair" />, api, role, role === 'Technician' ? 'technician' : 'other');
    await screen.findByRole('heading', { name: work.title });
    expect(screen.queryByRole('button', { name: 'Reject repair' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Confirm and close' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Reopen repair' })).not.toBeInTheDocument();
  });
test('expired reopening is unavailable and transition errors are displayed instead of reporting success', async () => {
  const api = jest.fn().mockImplementation(async (path: string, method?: string) => {
    if (method === 'POST') throw new Error('This repair changed. Refresh before trying again.');
    return path === '/work-orders/repair'
      ? { workOrder: work, history: [], comments: [], attachments: [], canReopen: false, reopenUntil: '2026-12-01T10:00:00Z' }
      : { units: [], floors: [] };
  });
  const refresh = jest.fn();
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
  Object.defineProperty(window, 'crypto', { configurable: true, value: { randomUUID: jest.fn(() => '20000000-0000-0000-0000-000000000001') } });
  const api = jest.fn().mockResolvedValue({ statement: { id: 'statement', total: 100 }, paid: 0, lines: [{ description: 'Rent', amount: 100 }] });
  api.mockImplementation(async (_path: string, method?: string) => {
    if (method === 'POST' && api.mock.calls.filter(([, verb]) => verb === 'POST').length === 1) throw new Error('Connection interrupted.');
    return { statement: { id: 'statement', total: 100 }, paid: 0, lines: [{ description: 'Rent', amount: 100 }] };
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
});
test('changing billing inputs invalidates a preview before statements can be issued', async () => {
  const api = jest.fn().mockImplementation(async (path: string) => path.endsWith('/preview')
    ? [{ unitId: 'unit', total: 100, lines: [{ description: 'Rent', amount: 100 }] }]
    : path === '/settings/catalog' ? [] : path.endsWith('/map') ? { units: [], floors: [] } : { items: [], total: 0, page: 1, pageSize: 25 });
  workspace(<BillingPage />, api, 'BuildingManager', 'manager');
  fireEvent.change(screen.getByLabelText('Period starts'), { target: { value: '2026-10-01' } });
  fireEvent.change(screen.getByLabelText('Period ends (exclusive)'), { target: { value: '2026-11-01' } });
  fireEvent.change(screen.getByLabelText('Payment due date'), { target: { value: '2026-11-15' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Calculate billing preview' }));
  expect(await screen.findByRole('button', { name: 'Confirm and issue statements' })).toBeInTheDocument();
  fireEvent.change(screen.getByLabelText('Shared costs'), { target: { value: '50' } });
  expect(screen.queryByRole('button', { name: 'Confirm and issue statements' })).not.toBeInTheDocument();
});
