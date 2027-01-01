import React from 'react';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { Application } from './context';
import { BillingPage } from './billing';
import { BillingRecords } from './billing-records';
import { ApiError } from './api';
import type { Role } from './types';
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

function workspace(api: Mock, role: Role = 'BuildingManager', buildingId = 'building') {
  return <Application.Provider value={{
    api, profile: { id: 'manager', personId: 'person', roles: [{ id: 'role', role, buildingId: 'building' }] },
    buildings: [], buildingId, revision: 0, unreadCount: 0, refresh: vi.fn(), download: vi.fn(),
  }}><BillingPage /></Application.Provider>;
}
function fixture() {
  return vi.fn(async (path: string) => {
    if (path.startsWith('/billing/filter-options')) return { units: [{ id: 'unit', number: '101' }], meterUtilities: ['water'], tariffUtilities: ['water'] };
    if (path === '/settings/catalog') return [];
    if (path.endsWith('/map')) return { units: [{ id: 'unit', number: '101' }], floors: [] };
    if (path.endsWith('/billing-settings')) return { dueDays: 30, version: 'terms-version' };
    if (path.endsWith('/preview')) return [{
      unitId: 'unit', total: 110, dueDate: '2026-12-31', fingerprint: 'preview-key',
      lines: [{ description: 'Cleaning', amount: 10 }, { description: 'Rent', amount: 100 }],
    }];
    return { items: [], total: 0 };
  });
}
async function preview() {
  fireEvent.click(screen.getByRole('button', { name: 'Issue billing period' }));
  fireEvent.change(screen.getByLabelText('Period starts'), { target: { value: '2026-10-01' } });
  fireEvent.change(screen.getByLabelText('Period ends (exclusive)'), { target: { value: '2026-11-01' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Calculate billing preview' }));
  return screen.findByRole('dialog', { name: 'Preview (not yet issued)' });
}

test('billing preview is searchable, collapsible and minimized without losing the issuing payload', async () => {
  const api = fixture();
  render(workspace(api));
  const toolbar = within(screen.getByRole('toolbar', { name: 'Billing actions' }));
  expect(toolbar.getByRole('button', { name: 'Issue statements' })).toBeDisabled();
  const popup = await preview();
  expect(within(popup).getByText('Payment due: 2026-12-31')).toBeVisible();
  expect(within(popup).getByText('Cleaning: 10.00')).toBeVisible();
  const unit = within(popup).getByText('Unit 101 · 110.00');
  expect(unit.closest('details')).toHaveAttribute('open');
  fireEvent.change(within(popup).getByLabelText('Search preview details'), { target: { value: 'no such charge' } });
  expect(within(popup).getByText(/No matching statements/)).toBeVisible();
  fireEvent.change(within(popup).getByLabelText('Search preview details'), { target: { value: 'Cleaning' } });
  expect(within(popup).getByText('Cleaning: 10.00')).toBeVisible();
  fireEvent.click(within(popup).getByRole('button', { name: 'Minimize preview' }));
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  expect(toolbar.getByRole('button', { name: 'Issue statements' })).toBeEnabled();
  fireEvent.click(toolbar.getByRole('button', { name: 'Review preview' }));
  expect(await screen.findByRole('dialog', { name: 'Preview (not yet issued)' })).toBeVisible();
  expect(api.mock.calls.filter(([path]) => path.endsWith('/preview'))).toHaveLength(1);
});

test.each(['toolbar', 'popup'])('issuing from the %s confirms once, guards duplicate clicks and preserves the preview on error', async location => {
  const pending = Promise.withResolvers<never>();
  const api = fixture();
  const original = api.getMockImplementation()!;
  api.mockImplementation(path => path === '/billing-runs' ? pending.promise : original(path));
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
  render(workspace(api));
  const popup = await preview();
  if (location === 'toolbar') fireEvent.click(within(popup).getByRole('button', { name: 'Minimize preview' }));
  const button = screen.getByRole('button', { name: location === 'toolbar' ? 'Issue statements' : 'Confirm and issue statements' });
  fireEvent.click(button);
  expect(api.mock.calls.filter(([path]) => path === '/billing-runs')).toHaveLength(0);
  confirm.mockReturnValue(true);
  fireEvent.click(button); fireEvent.click(button);
  expect(api.mock.calls.filter(([path]) => path === '/billing-runs')).toHaveLength(1);
  expect(api).toHaveBeenCalledWith('/billing-runs', 'POST', expect.objectContaining({ expectedFingerprints: ['preview-key'] }));
  if (location === 'popup') {
    expect(screen.getByRole('button', { name: 'Minimize preview' })).toBeDisabled();
    fireEvent(screen.getByRole('dialog'), new Event('cancel', { cancelable: true }));
    expect(screen.getByRole('dialog')).toBeInTheDocument();
  }
  await act(async () => pending.reject(new ApiError(409, 'Charges changed. Preview again.')));
  expect(await screen.findByRole('alert')).toHaveTextContent('Charges changed. Preview again.');
  expect(button).toBeEnabled();
  confirm.mockRestore();
});

test('changing buildings discards the old preview and ignores late preview responses', async () => {
  const pending = Promise.withResolvers<[]>();
  const api = fixture();
  const original = api.getMockImplementation()!;
  api.mockImplementation(path => path.endsWith('/preview') ? pending.promise : original(path));
  const view = render(workspace(api));
  fireEvent.click(screen.getByRole('button', { name: 'Issue billing period' }));
  fireEvent.change(screen.getByLabelText('Period starts'), { target: { value: '2026-10-01' } });
  fireEvent.change(screen.getByLabelText('Period ends (exclusive)'), { target: { value: '2026-11-01' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Calculate billing preview' }));
  await waitFor(() => expect(api.mock.calls.some(([path]) => path.endsWith('/preview'))).toBe(true));
  view.rerender(workspace(api, 'BuildingManager', 'other-building'));
  view.rerender(workspace(api));
  await act(async () => pending.resolve([]));
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  expect(screen.queryByText(/Preview ready/)).not.toBeInTheDocument();
  view.rerender(workspace(api));
  expect(screen.getByRole('button', { name: 'Issue statements' })).toBeDisabled();
});

test('billing input drafts retain edits and stable expense identities across removal and reopening', async () => {
  const api = fixture();
  render(workspace(api));
  const popup = await preview();
  fireEvent.click(within(popup).getByRole('button', { name: 'Edit billing inputs' }));
  fireEvent.change(screen.getByLabelText('Shared costs'), { target: { value: '73.50' } });
  fireEvent.click(screen.getByRole('button', { name: 'Add common expense' }));
  fireEvent.change(screen.getByLabelText('Expense 1 name'), { target: { value: 'Cleaning' } });
  fireEvent.change(screen.getByLabelText('Expense 1 amount'), { target: { value: '12' } });
  fireEvent.click(screen.getByRole('button', { name: 'Add common expense' }));
  fireEvent.change(screen.getByLabelText('Expense 2 name'), { target: { value: 'Lift' } });
  fireEvent.change(screen.getByLabelText('Expense 2 amount'), { target: { value: '27' } });
  fireEvent.click(screen.getByRole('button', { name: 'Remove expense 1' }));
  fireEvent.click(screen.getByRole('button', { name: 'Close billing period' }));
  expect(screen.getByRole('button', { name: 'Issue statements' })).toBeDisabled();
  fireEvent.click(screen.getByRole('button', { name: 'Issue billing period' }));
  expect(screen.getByLabelText('Shared costs')).toHaveValue(73.5);
  expect(screen.getByLabelText('Expense 1 name')).toHaveValue('Lift');
  expect(screen.getByLabelText('Expense 1 amount')).toHaveValue(27);
  fireEvent.submit(screen.getByRole('form', { name: 'Calculate billing preview' }));
  await screen.findByRole('dialog', { name: 'Preview (not yet issued)' });
  expect(api).toHaveBeenLastCalledWith('/billing-runs/preview', 'POST', expect.objectContaining({
    sharedCost: 73.5, expenses: [{ name: 'Lift', amount: 27 }],
  }));
});

test.each(['Resident', 'Administrator'] as const)('%s keeps permitted searches without gaining billing mutations', async role => {
  render(workspace(fixture(), role));
  expect(screen.queryByRole('button', { name: 'Update payment terms' })).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Issue billing period' })).not.toBeInTheDocument();
  expect(screen.getByLabelText('Search statements')).toBeVisible();
  expect(screen.getByLabelText('Search meters')).toBeVisible();
});

test('a statement stays open until both concurrent financial actions finish', async () => {
  const payment = Promise.withResolvers<never>(), adjustment = Promise.withResolvers<never>();
  const original = fixture().getMockImplementation()!;
  const api = vi.fn().mockImplementation((path: string) => {
    if (path.endsWith('/simulated-payments')) return payment.promise;
    if (path.endsWith('/adjustments')) return adjustment.promise;
    if (path === '/statements/statement') return Promise.resolve({
      statement: { id: 'statement', total: 100 }, paid: 0, lines: [], adjustments: [], payments: [],
      adjustedTotal: 100, balance: 100, dueDate: '2026-12-31',
    });
    if (path.startsWith('/statements?')) return Promise.resolve({
      items: [{ id: 'statement', unitId: 'unit', total: 100, adjustmentTotal: 0, balance: 100,
        issuedAt: '2026-12-01T00:00:00Z', overdue: false }], total: 1,
    });
    return original(path);
  });
  render(workspace(api));
  fireEvent.click(await screen.findByRole('button', { name: 'View statement' }));
  const paymentForm = await screen.findByRole('form', { name: 'Record simulated payment' });
  const adjustmentForm = screen.getByRole('form', { name: 'Add statement adjustment' });
  fireEvent.change(within(paymentForm).getByLabelText('Payment method'), { target: { value: 'Cash simulation' } });
  fireEvent.change(within(paymentForm).getByLabelText('Payment reference'), { target: { value: 'Synthetic receipt' } });
  fireEvent.change(within(adjustmentForm).getByLabelText('Adjustment amount'), { target: { value: '1' } });
  fireEvent.change(within(adjustmentForm).getByLabelText('Adjustment reason'), { target: { value: 'Synthetic correction' } });
  fireEvent.submit(paymentForm); fireEvent.submit(adjustmentForm);
  await waitFor(() => expect(api.mock.calls.filter(([path]) =>
    path.endsWith('/simulated-payments') || path.endsWith('/adjustments'))).toHaveLength(2));
  const close = screen.getByRole('button', { name: 'Close statement' });
  expect(close).toBeDisabled();
  await act(async () => payment.reject(new Error('Payment not completed.')));
  expect(close).toBeDisabled();
  fireEvent(screen.getByRole('dialog'), new Event('cancel', { cancelable: true }));
  expect(screen.getByRole('dialog')).toBeInTheDocument();
  await act(async () => adjustment.reject(new Error('Adjustment not completed.')));
  expect(close).toBeEnabled();
});

test('billing records search and facets include later API pages and reset local pagination', async () => {
  const items = Array.from({ length: 101 }, (_, index) => ({
    id: `${index}`, serialNumber: `Synthetic-${index}`, utility: index === 100 ? 'gas' : 'water',
    installedOn: index === 100 ? '2026-12-01' : '2026-11-30',
  }));
  const api = vi.fn().mockImplementation(async (path: string) => ({
    items: path.includes('page=2') ? items.slice(100) : items.slice(0, 100), total: 101,
  }));
  render(<BillingRecords api={api} path="/meters?buildingId=building" revision={0} title="Meters"
    columns={['Serial']} searchText={item => item.serialNumber}
    dateFilter={{ label: 'Installation date', value: item => item.installedOn }}
    facets={[{ name: 'utility', value: item => item.utility }]}>{item => <td>{item.serialNumber}</td>}</BillingRecords>);
  await screen.findByText('101 of 101 records match.');
  fireEvent.click(screen.getByRole('button', { name: 'Next' }));
  expect(screen.getByText('Page 2 of 5 · 101 records')).toBeVisible();
  fireEvent.change(screen.getByLabelText('Search meters'), { target: { value: '  SYNTHETIC-100  ' } });
  fireEvent.change(screen.getByLabelText('Meters from date'), { target: { value: '2026-12-01' } });
  fireEvent.change(screen.getByLabelText('Meters to date'), { target: { value: '2026-12-01' } });
  expect(screen.getByText('Synthetic-100')).toBeVisible();
  expect(screen.getByText('Page 1 of 1 · 1 records')).toBeVisible();
  fireEvent.change(screen.getByLabelText('Filter meters by utility'), { target: { value: 'water' } });
  expect(screen.getByText(/No matching records/)).toBeVisible();
  fireEvent.click(screen.getByRole('button', { name: 'Clear meters filters' }));
  expect(screen.getByText('101 of 101 records match.')).toBeVisible();
  expect(screen.getByLabelText('Meters from date')).toHaveValue('');
  expect(screen.getByLabelText('Meters to date')).toHaveValue('');
  expect(api.mock.calls).toHaveLength(2);
});

test('statement columns use UTC issuance and authoritative balances, including paid and credit balances', async () => {
  const original = fixture().getMockImplementation()!;
  const api = vi.fn().mockImplementation(async (path: string) => {
    if (!path.startsWith('/statements?')) return original(path);
    const parameters = new URL(path, 'https://example.invalid').searchParams;
    const items = [
      { id: 'partial', unitId: 'unit', total: 100, adjustmentTotal: -10, balance: 65,
        issuedAt: '2026-12-02T00:30:00+02:00', overdue: false },
      { id: 'paid', unitId: 'paid-unit', total: 100, adjustmentTotal: 0, balance: 0,
        issuedAt: '2026-12-03T00:00:00Z', overdue: false },
      { id: 'credit', unitId: 'credit-unit', total: 100, adjustmentTotal: -10, balance: -10,
        issuedAt: '2026-12-04T00:00:00Z', overdue: true },
    ].filter(item => {
      const day = new Date(item.issuedAt).toISOString().slice(0, 10);
      return (!parameters.get('from') || day >= parameters.get('from')!) && (!parameters.get('until') || day <= parameters.get('until')!);
    });
    return { items, total: items.length, pageSize: 25 };
  });
  const view = render(workspace(api));
  const region = within(await screen.findByRole('region', { name: 'Statements records' }));
  await waitFor(() => expect(region.getAllByRole('row')).toHaveLength(4));
  expect(region.getAllByRole('columnheader').map(cell => cell.textContent)).toEqual([
    'Unit', 'Issue date (UTC)', 'Adjusted statement total', 'Outstanding balance', 'Status', 'Details',
  ]);
  expect(within(region.getAllByRole('row')[1]).getAllByRole('cell').map(cell => cell.textContent)).toEqual([
    '101', '2026-12-01', '90.00', '65.00', 'Issued', 'View statement',
  ]);
  expect(region.getByText('0.00')).toBeVisible();
  expect(region.getByText('-10.00 (credit)')).toBeVisible();
  fireEvent.change(screen.getByLabelText('Statements from date'), { target: { value: '2026-12-01' } });
  fireEvent.change(screen.getByLabelText('Statements to date'), { target: { value: '2026-12-01' } });
  await waitFor(() => expect(within(screen.getByRole('region', { name: 'Statements records' })).getAllByRole('row')).toHaveLength(2));
  expect(screen.getByText('65.00')).toBeVisible();
  view.rerender(workspace(api, 'BuildingManager', 'other-building'));
  expect(screen.getByLabelText('Statements from date')).toHaveValue('');
  expect(screen.getByLabelText('Statements to date')).toHaveValue('');
  view.rerender(workspace(api));
  expect(screen.getByLabelText('Statements from date')).toHaveValue('');
  expect(screen.getByLabelText('Statements to date')).toHaveValue('');
});

test('date filters support open ranges and unknown dates and reject reversed ranges without misleading results', async () => {
  const items = [
    { id: 'early', serialNumber: 'Early meter', installedOn: '2026-11-30' },
    { id: 'boundary', serialNumber: 'Boundary meter', installedOn: '2026-12-01' },
    { id: 'late', serialNumber: 'Late meter', installedOn: '2026-12-02' },
    { id: 'unknown', serialNumber: 'Unknown meter', installedOn: null },
  ];
  const api = vi.fn().mockResolvedValue({ items, total: items.length });
  render(<BillingRecords api={api} path="/meters?buildingId=building" revision={0} title="Meters"
    columns={['Serial']} searchText={item => item.serialNumber}
    dateFilter={{ label: 'Installation date', value: item => item.installedOn }}>
    {item => <td>{item.serialNumber}</td>}
  </BillingRecords>);
  await screen.findByText('Unknown meter');
  fireEvent.change(screen.getByLabelText('Meters from date'), { target: { value: '2026-12-01' } });
  expect(screen.getByText('Boundary meter')).toBeVisible();
  expect(screen.getByText('Late meter')).toBeVisible();
  expect(screen.queryByText('Unknown meter')).not.toBeInTheDocument();
  fireEvent.change(screen.getByLabelText('Meters to date'), { target: { value: '2026-11-30' } });
  expect(screen.getByRole('alert')).toHaveTextContent('From date must be on or before To date.');
  expect(screen.getByLabelText('Meters from date')).toHaveAttribute('aria-invalid', 'true');
  expect(screen.queryByRole('table')).not.toBeInTheDocument();
  expect(screen.queryByText(/\d+ of \d+ records match/)).not.toBeInTheDocument();
  fireEvent.change(screen.getByLabelText('Meters from date'), { target: { value: '' } });
  expect(screen.getByText('Early meter')).toBeVisible();
  expect(screen.queryByText('Boundary meter')).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Clear meters filters' }));
  expect(screen.getByText('Unknown meter')).toBeVisible();
  expect(screen.getByText('4 of 4 records match.')).toBeVisible();
});

test('a later-page read error is not presented as an empty or complete filtered dataset and can retry', async () => {
  let fails = true;
  const api = vi.fn().mockImplementation(async (path: string) => {
    if (path.includes('page=2')) {
      if (fails) throw new ApiError(403, 'Not permitted to read these records.');
      return { items: [{ id: 'last', serialNumber: 'Last meter' }], total: 2 };
    }
    return { items: [{ id: 'first', serialNumber: 'First meter' }], total: 2 };
  });
  render(<BillingRecords api={api} path="/meters?buildingId=building" revision={0} title="Meters"
    columns={['Serial']} searchText={item => item.serialNumber}>{item => <td>{item.serialNumber}</td>}</BillingRecords>);
  expect(screen.getByRole('status')).toHaveTextContent('Loading meters...');
  expect(await screen.findByRole('alert')).toHaveTextContent('Not permitted');
  expect(screen.queryByText('No records found.')).not.toBeInTheDocument();
  expect(screen.queryByText('First meter')).not.toBeInTheDocument();
  fails = false;
  fireEvent.click(screen.getByRole('button', { name: 'Retry loading records' }));
  expect(await screen.findByText('Last meter')).toBeVisible();
  expect(screen.getByText('2 of 2 records match.')).toBeVisible();
});
