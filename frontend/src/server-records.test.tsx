import React from 'react';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { ServerRecords } from './server-records';
import { ApiError } from './api';
import type { Mock } from 'vitest';

const sorts = [{ value: 'serial', label: 'Serial' }, { value: 'newest', label: 'Newest' }];
const records = Array.from({ length: 61 }, (_, index) => ({ id: `${index}`, serialNumber: `Synthetic-${index}` }));
const options = [{ name: 'utility', options: [{ value: 'gas', label: 'Gas' }] }];
function table(api: Mock, path: `/meters?${string}` = '/meters?buildingId=building', revision = 0) {
  return <ServerRecords api={api} path={path} revision={revision} title="Meters" columns={['Serial']} sorts={sorts}
    facets={options} dateFilter="Installation date">{item => <td>{item.serialNumber}</td>}</ServerRecords>;
}
function page(path: string, items = records) {
  const query = new URL(path, 'https://example.invalid').searchParams;
  const pageNumber = Number(query.get('page'));
  const pageSize = Number(query.get('pageSize'));
  return { items: items.slice((pageNumber - 1) * pageSize, pageNumber * pageSize), total: items.length, pageSize };
}

test('bounded server collections send filters and reset paging on search, sort and size changes', async () => {
  const api = vi.fn(async (path: string) => page(path));
  render(table(api));
  await screen.findByText('Synthetic-0');
  expect(api).toHaveBeenCalledTimes(1);
  expect(screen.queryByText('Synthetic-25')).not.toBeInTheDocument();
  expect(screen.getByText('Page 1 · 61 records')).toBeVisible();
  const pager = within(screen.getByRole('group', { name: 'Meters pages' }));
  fireEvent.click(pager.getByText('Next'));
  await screen.findByText('Synthetic-25');
  fireEvent.change(screen.getByLabelText('Search meters'), { target: { value: '  Synthetic-60  ' } });
  await waitFor(() => expect(api).toHaveBeenLastCalledWith(expect.stringContaining('page=1&pageSize=25&sort=serial&search=Synthetic-60')));
  fireEvent.change(screen.getByLabelText('Filter meters by utility'), { target: { value: 'gas' } });
  fireEvent.change(screen.getByLabelText('Meters from date'), { target: { value: '2026-03-15' } });
  fireEvent.change(screen.getByLabelText('Meters to date'), { target: { value: '2026-03-15' } });
  fireEvent.change(screen.getByLabelText('Sort meters'), { target: { value: 'newest' } });
  fireEvent.change(screen.getByLabelText('Rows per page for meters'), { target: { value: '50' } });
  await waitFor(() => {
    const query = new URL(api.mock.lastCall![0], 'https://example.invalid').searchParams;
    expect(Object.fromEntries(query)).toEqual({
      buildingId: 'building', page: '1', pageSize: '50', search: 'Synthetic-60',
      sort: 'newest', utility: 'gas', from: '2026-03-15', until: '2026-03-15',
    });
  });
  fireEvent.change(screen.getByLabelText('Meters to date'), { target: { value: '2026-03-14' } });
  expect(screen.getByRole('alert')).toHaveTextContent('From date must be on or before To date.');
  expect(screen.queryByRole('table')).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.includes('until=2026-03-14'))).toBe(false);
  fireEvent.click(screen.getByText('Clear meters filters'));
  await screen.findByText('Synthetic-0');
  expect(screen.getByLabelText('Filter meters by utility')).toHaveValue('');
});

test('query and account changes discard old rows and reject late scoped responses', async () => {
  const late = Promise.withResolvers<ReturnType<typeof page>>();
  const api = vi.fn(async (path: string) => path.includes('search=slow') ? late.promise : page(path));
  const view = render(table(api));
  await screen.findByText('Synthetic-0');
  fireEvent.change(screen.getByLabelText('Search meters'), { target: { value: 'slow' } });
  expect(screen.queryByText('Synthetic-0')).not.toBeInTheDocument();
  view.rerender(table(api, '/meters?buildingId=other'));
  await screen.findByText('Synthetic-0');
  expect(screen.getByLabelText('Search meters')).toHaveValue('');
  await act(async () => late.resolve({ items: [{ id: 'old', serialNumber: 'Old private meter' }], total: 1, pageSize: 25 }));
  expect(screen.queryByText('Old private meter')).not.toBeInTheDocument();
  fireEvent.click(within(screen.getByRole('group', { name: 'Meters pages' })).getByText('Next'));
  await screen.findByText('Synthetic-25');
  const otherAccount = vi.fn(async (path: string) => page(path, [{ id: 'new', serialNumber: 'New account meter' }]));
  view.rerender(table(otherAccount, '/meters?buildingId=other'));
  await screen.findByText('New account meter');
  expect(otherAccount).toHaveBeenCalledWith(expect.stringContaining('page=1&pageSize=25'));
  expect(screen.queryByText('Synthetic-25')).not.toBeInTheDocument();
});

test('a failed page can retry and mutation shrinkage recovers the last valid page', async () => {
  let fails = true;
  let items = records.slice(0, 26);
  const api = vi.fn(async (path: string) => {
    if (path.includes('page=2&') && fails) throw new ApiError(503, 'Page unavailable.');
    return page(path, items);
  });
  const view = render(table(api));
  await screen.findByText('Synthetic-0');
  fireEvent.click(within(screen.getByRole('group', { name: 'Meters pages' })).getByText('Next'));
  expect(await screen.findByRole('alert')).toHaveTextContent('Page unavailable.');
  expect(screen.queryByText('No records found.')).not.toBeInTheDocument();
  fails = false;
  fireEvent.click(screen.getByText('Retry loading records'));
  await screen.findByText('Synthetic-25');
  items = records.slice(0, 1);
  view.rerender(table(api, '/meters?buildingId=building', 1));
  await screen.findByText('Synthetic-0');
  expect(screen.getByText('Page 1 · 1 records')).toBeVisible();
  expect(screen.queryByText('Synthetic-25')).not.toBeInTheDocument();
});
