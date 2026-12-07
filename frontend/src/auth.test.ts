export {};
beforeEach(() => { vi.resetModules(); });
afterEach(() => { vi.restoreAllMocks(); });

test('rejects unknown cookie authentication modes', async () => {
  const { validateConfig } = await import('./auth');
  expect(() => validateConfig({ mode: 'invalid' as 'Local' })).toThrow('Deployment configuration');
});
test('Microsoft sign-in initializes a cookie session without browser tokens or storage', async () => {
  const storage = vi.spyOn(Storage.prototype, 'setItem');
  const fetchMock = vi.fn().mockResolvedValue({
    ok: true, status: 200, headers: { get: () => null }, json: async () => ({ signedIn: true, name: 'Synthetic resident' }),
  });
  global.fetch = fetchMock;
  const { initializeAuth } = await import('./auth');
  const first = initializeAuth({ mode: 'Entra' });
  expect(initializeAuth({ mode: 'Entra' })).toBe(first);
  const auth = await first;
  expect(auth.signedIn).toBe(true);
  expect(fetchMock).toHaveBeenCalledTimes(1);
  expect(fetchMock).toHaveBeenCalledWith('/api/v1/auth/session', expect.objectContaining({ credentials: 'same-origin' }));
  expect('token' in auth).toBe(false);
  expect(storage).not.toHaveBeenCalled();
});
test('local sign-in and sign-out use only cookie requests and CSRF protection', async () => {
  const storage = vi.spyOn(Storage.prototype, 'setItem');
  const fetchMock = vi.fn().mockImplementation(async (url: string) => ({
    ok: true, status: url.endsWith('/logout') ? 204 : 200, headers: { get: () => null },
    json: async () => url.endsWith('/csrf') ? { token: 'csrf' } : { signedIn: false, name: 'Test' },
  }));
  global.fetch = fetchMock;
  const { initializeAuth } = await import('./auth');
  const auth = await initializeAuth({ mode: 'Local' });
  await auth.signIn('testresident', 'synthetic-password');
  await auth.signOut();
  expect(fetchMock).toHaveBeenCalledWith('/api/v1/auth/login', expect.objectContaining({
    credentials: 'same-origin', headers: { 'X-CSRF-TOKEN': 'csrf', 'Content-Type': 'application/json' },
    body: '{"userName":"testresident","password":"synthetic-password"}',
  }));
  expect(fetchMock).toHaveBeenCalledWith('/api/v1/auth/logout', expect.objectContaining({ method: 'POST', credentials: 'same-origin' }));
  expect(storage).not.toHaveBeenCalled();
});
