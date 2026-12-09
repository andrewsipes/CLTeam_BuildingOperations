import { ApiError, request, resetCsrfToken, clearSessionExpiry } from './api';

const fetchMock = vi.fn();
beforeEach(() => { global.fetch = fetchMock; fetchMock.mockReset(); resetCsrfToken(); clearSessionExpiry(); });
afterEach(() => { clearSessionExpiry(); vi.useRealTimers(); });
test('cookie mutations share a CSRF initialization and refresh it when identity changes', async () => {
  fetchMock.mockImplementation(async (url: string) => ({
    ok: true, status: url.endsWith('/csrf') ? 200 : 204, json: async () => ({ token: 'synthetic-csrf' }),
  }));
  await Promise.all([request('/auth/login', 'POST', {}), request('/auth/login', 'POST', {})]);
  expect(fetchMock.mock.calls.filter(([url]) => url.endsWith('/csrf'))).toHaveLength(1);
  expect(fetchMock).toHaveBeenCalledWith('/api/v1/auth/login', expect.objectContaining({
    credentials: 'same-origin', headers: { 'X-CSRF-TOKEN': 'synthetic-csrf', 'Content-Type': 'application/json' },
  }));
  resetCsrfToken();
  await request('/auth/logout', 'POST');
  expect(fetchMock.mock.calls.filter(([url]) => url.endsWith('/csrf'))).toHaveLength(2);
});
test('sends cookies and CSRF protection instead of bearer tokens', async () => {
  fetchMock.mockImplementation(async (url: string) => ({ ok: true, status: 201,
    json: async () => url.endsWith('/csrf') ? { token: 'synthetic-csrf' } : { id: 'repair' } }));
  expect(await request('/work-orders', 'POST', { title: 'Leak' })).toEqual({ id: 'repair' });
  expect(fetchMock).toHaveBeenCalledWith('/api/v1/work-orders', expect.objectContaining({
    method: 'POST', credentials: 'same-origin', headers: { 'X-CSRF-TOKEN': 'synthetic-csrf', 'Content-Type': 'application/json' },
    body: '{"title":"Leak"}',
  }));
});
test('preserves ProblemDetails and the request reference for a failed mutation', async () => {
  fetchMock.mockImplementation(async (url: string) => url.endsWith('/csrf') ? {
    ok: true, status: 200, json: async () => ({ token: 'csrf' }),
  } : { ok: false, status: 409,
    text: async () => JSON.stringify({ detail: 'The repair changed. Reload it.', traceId: 'reference' }),
    headers: { get: (name: string) => name === 'content-type' ? 'application/problem+json' : null },
  });
  await expect(request('/work-orders/one', 'PUT', {})).rejects.toEqual(
    new ApiError(409, 'The repair changed. Reload it.', 'reference'));
});
test('leaves multipart boundaries to the browser and handles a no-content response', async () => {
  fetchMock.mockImplementation(async () => ({ ok: true, status: 204, json: async () => ({ token: 'csrf' }) }));
  const body = new FormData(); body.set('file', new Blob(['image']), 'example.png');
  await expect(request('/work-orders/one/attachments', 'POST', body)).resolves.toBeUndefined();
  expect(fetchMock.mock.calls[1][1].headers).toEqual({ 'X-CSRF-TOKEN': 'csrf' });
  expect(fetchMock.mock.calls[1][1].body).toBe(body);
});
test('preserves MVC field errors separately from the problem title and correlation reference', async () => {
  const errors = { Title: ['A title is required.'], '$.unitId': ['Enter a valid unit.'] };
  fetchMock.mockResolvedValue(Response.json({ title: 'Validation failed.', traceId: 'ref', errors }, {
    status: 400, headers: { 'Content-Type': 'application/problem+json' },
  }));
  await expect(request('/work-orders')).rejects.toMatchObject({ status: 400, traceId: 'ref', fieldErrors: errors });
});
test('server expiration updates the deadline and an expired session returns to sign-in', async () => {
  vi.useFakeTimers();
  const expired = vi.fn();
  window.addEventListener('buildingops:session-expired', expired);
  fetchMock.mockResolvedValue({ ok: true, status: 200, json: async () => ({}),
    headers: { get: () => new Date(Date.now() + 1000).toISOString() } });
  await request('/me');
  vi.advanceTimersByTime(900);
  expect(expired).not.toHaveBeenCalled();
  await request('/me');
  vi.advanceTimersByTime(900);
  expect(expired).not.toHaveBeenCalled();
  vi.advanceTimersByTime(100);
  expect(expired).toHaveBeenCalledTimes(1);
  window.removeEventListener('buildingops:session-expired', expired);
});
test('an API 401 expires the session but a rejected password does not', async () => {
  const expired = vi.fn();
  window.addEventListener('buildingops:session-expired', expired);
  fetchMock.mockImplementation(async (url: string) => url.endsWith('/csrf') ? {
    ok: true, status: 200, json: async () => ({ token: 'csrf' }),
  } : { ok: false, status: 401, headers: { get: () => null }, text: async () => '' });
  await expect(request('/auth/login', 'POST', {})).rejects.toBeInstanceOf(ApiError);
  expect(expired).not.toHaveBeenCalled();
  await expect(request('/me')).rejects.toBeInstanceOf(ApiError);
  expect(expired).toHaveBeenCalledTimes(1);
  window.removeEventListener('buildingops:session-expired', expired);
});
