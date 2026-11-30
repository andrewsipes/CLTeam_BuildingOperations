import { ApiError, request, resetCsrfToken } from './api';

const fetchMock = jest.fn();
beforeEach(() => { global.fetch = fetchMock; fetchMock.mockReset(); resetCsrfToken(); });
test('cookie mutations share a CSRF initialization and refresh it when identity changes', async () => {
  fetchMock.mockImplementation(async (url: string) => ({
    ok: true, status: url.endsWith('/csrf') ? 200 : 204, json: async () => ({ token: 'synthetic-csrf' }),
  }));
  await Promise.all([request('', '/auth/login', 'POST', {}), request('', '/auth/login', 'POST', {})]);
  expect(fetchMock.mock.calls.filter(([url]) => url.endsWith('/csrf'))).toHaveLength(1);
  expect(fetchMock).toHaveBeenCalledWith('/api/v1/auth/login', expect.objectContaining({
    credentials: 'same-origin', headers: { 'X-CSRF-TOKEN': 'synthetic-csrf', 'Content-Type': 'application/json' },
  }));
  resetCsrfToken();
  await request('', '/auth/logout', 'POST');
  expect(fetchMock.mock.calls.filter(([url]) => url.endsWith('/csrf'))).toHaveLength(2);
});
test('sends an API-scoped bearer token and JSON body', async () => {
  fetchMock.mockResolvedValue({ ok: true, status: 201, json: async () => ({ id: 'repair' }) });
  expect(await request('synthetic', '/work-orders', 'POST', { title: 'Leak' })).toEqual({ id: 'repair' });
  expect(fetchMock).toHaveBeenCalledWith('/api/v1/work-orders', expect.objectContaining({
    method: 'POST', headers: { Authorization: 'Bearer synthetic', 'Content-Type': 'application/json' },
    body: '{"title":"Leak"}',
  }));
});
test('preserves ProblemDetails and the request reference for a failed mutation', async () => {
  fetchMock.mockResolvedValue({ ok: false, status: 409,
    text: async () => JSON.stringify({ detail: 'The repair changed. Reload it.', traceId: 'reference' }),
    headers: { get: (name: string) => name === 'content-type' ? 'application/problem+json' : null },
  });
  await expect(request('synthetic', '/work-orders/one', 'PUT', {})).rejects.toEqual(
    new ApiError(409, 'The repair changed. Reload it.', 'reference'));
});
test('leaves multipart boundaries to the browser and handles a no-content response', async () => {
  fetchMock.mockResolvedValue({ ok: true, status: 204 });
  const body = new FormData(); body.set('file', new Blob(['image']), 'example.png');
  await expect(request('synthetic', '/work-orders/one/attachments', 'POST', body)).resolves.toBeUndefined();
  expect(fetchMock.mock.calls[0][1].headers).toEqual({ Authorization: 'Bearer synthetic' });
  expect(fetchMock.mock.calls[0][1].body).toBe(body);
});
