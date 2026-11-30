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
function workspace(children: React.ReactNode, api: jest.Mock, role: Role, id = 'resident') {
  return render(<Application.Provider value={{
    api, profile: { id, personId: 'person', roles: [{ id: 'grant', role, buildingId: 'building' }] },
    buildings: [{ id: 'building', name: 'Synthetic building', address: 'Example', version: '' }],
    buildingId: 'building', revision: 0, refresh: jest.fn(), download: jest.fn(),
  }}>{children}</Application.Provider>);
}
test('a resident can close their resolved repair but never fetches staff notes', async () => {
  const api = jest.fn().mockImplementation(async (path: string) => path === '/work-orders/repair'
    ? { workOrder: work, history: [{ status: 'Resolved', at: work.dueAt }], comments: [], attachments: [] }
    : { units: [], floors: [] });
  workspace(<WorkOrderPage id="repair" />, api, 'Resident');
  expect(await screen.findByRole('heading', { name: 'Synthetic leak' })).toBeInTheDocument();
  expect(screen.queryByText('Private staff notes')).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.includes('internal-notes'))).toBe(false);
  expect(screen.getByLabelText('Next status')).toHaveValue('Closed');
  fireEvent.submit(screen.getByRole('form', { name: 'Update repair status' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/work-orders/repair/transitions', 'POST',
    { status: 'Closed', version: 'AAAAAAAAAAE=' }));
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
    : path.endsWith('/map') ? { units: [], floors: [] } : { items: [], total: 0, page: 1, pageSize: 25 });
  workspace(<BillingPage />, api, 'BuildingManager', 'manager');
  fireEvent.change(screen.getByLabelText('Period starts'), { target: { value: '2026-10-01' } });
  fireEvent.change(screen.getByLabelText('Period ends (exclusive)'), { target: { value: '2026-11-01' } });
  fireEvent.change(screen.getByLabelText('Payment due date'), { target: { value: '2026-11-15' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Calculate billing preview' }));
  expect(await screen.findByRole('button', { name: 'Confirm and issue statements' })).toBeInTheDocument();
  fireEvent.change(screen.getByLabelText('Shared costs'), { target: { value: '50' } });
  expect(screen.queryByRole('button', { name: 'Confirm and issue statements' })).not.toBeInTheDocument();
});
