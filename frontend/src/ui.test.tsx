import { act, fireEvent, render, renderHook, screen, waitFor } from '@testing-library/react';
import { request } from './api';
import { Collection, useLoad } from './ui';
import type { Api } from './types';

afterEach(() => vi.unstubAllGlobals());

test('hides data from the old resource and ignores its late response', async () => {
  const pending = Promise.withResolvers<string>();
  const { result, rerender } = renderHook(({ resource }) => useLoad(
    () => resource === 'pending' ? pending.promise : Promise.resolve(resource), [resource],
  ), { initialProps: { resource: 'first' } });

  await waitFor(() => expect(result.current.data).toBe('first'));
  rerender({ resource: 'pending' });
  expect(result.current).toMatchObject({ data: undefined, loading: true });
  rerender({ resource: 'latest' });
  await waitFor(() => expect(result.current.data).toBe('latest'));

  await act(async () => pending.resolve('stale'));
  expect(result.current).toMatchObject({ data: 'latest', loading: false });
});

test('retains the workspace data while refreshing and reports a failed refresh', async () => {
  const pending = Promise.withResolvers<string>();
  const { result, rerender } = renderHook(({ revision }) => useLoad(
    () => revision ? pending.promise : Promise.resolve('workspace'), [revision], true,
  ), { initialProps: { revision: 0 } });

  await waitFor(() => expect(result.current.data).toBe('workspace'));
  rerender({ revision: 1 });
  expect(result.current).toMatchObject({ data: 'workspace', loading: true });

  const error = new Error('Refresh failed');
  await act(async () => pending.reject(error));
  expect(result.current).toEqual({ data: undefined, error, loading: false });
});

test('starts a new collection path on page one without requesting the old page', async () => {
  const fetchMock = vi.fn(() => Promise.resolve(Response.json({
    items: [{ id: 'one' }], total: 50, pageSize: 25,
  })));
  vi.stubGlobal('fetch', fetchMock);
  const api: Api = (path, method, body) => request(path, method, body);
  const collection = (path: `/work-orders?${string}`) => (
    <Collection api={api} path={path} revision={0}>{item => item.id}</Collection>
  );
  const { rerender } = render(collection('/work-orders?status=Assigned'));
  fireEvent.click(await screen.findByRole('button', { name: 'Next' }));
  await screen.findByText(/Page 2/);

  fetchMock.mockClear();
  rerender(collection('/work-orders?status=Resolved'));
  await screen.findByText(/Page 1/);
  expect(fetchMock).toHaveBeenCalledExactlyOnceWith(
    '/api/v1/work-orders?status=Resolved&page=1&pageSize=25', expect.any(Object),
  );
});

test('a collection retries the same filtered page after an API outage', async () => {
  const retry = Promise.withResolvers<Response>();
  const fetchMock = vi.fn()
    .mockResolvedValueOnce(Response.json({ items: [{ id: 'first' }], total: 26, pageSize: 25 }))
    .mockResolvedValueOnce(Response.json({ detail: 'Records temporarily unavailable.' }, { status: 503 }))
    .mockReturnValueOnce(retry.promise);
  vi.stubGlobal('fetch', fetchMock);
  render(<Collection api={request} path="/work-orders?status=Assigned" revision={0}>{item => item.id}</Collection>);

  fireEvent.click(await screen.findByRole('button', { name: 'Next' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('Records temporarily unavailable.');
  expect(screen.queryByText('No records found.')).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Retry loading records' }));
  expect(screen.getByRole('status')).toHaveTextContent('Loading...');
  retry.resolve(Response.json({ items: [{ id: 'recovered' }], total: 26, pageSize: 25 }));
  expect(await screen.findByText('recovered')).toBeVisible();
  expect(screen.getByText('Page 2 · 26 records')).toBeVisible();
  expect(fetchMock.mock.calls.map(([url]) => url)).toEqual([
    '/api/v1/work-orders?status=Assigned&page=1&pageSize=25',
    '/api/v1/work-orders?status=Assigned&page=2&pageSize=25',
    '/api/v1/work-orders?status=Assigned&page=2&pageSize=25',
  ]);
});
