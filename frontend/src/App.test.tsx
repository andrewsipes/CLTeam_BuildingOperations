import React from 'react';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import App from './App';
import { initializeAuth } from './auth';
import { replaceSessionPage } from './session-navigation';

vi.mock('./auth', () => ({ initializeAuth: vi.fn() }));
vi.mock('./session-navigation', () => ({ replaceSessionPage: vi.fn() }));
const navigate = vi.mocked(replaceSessionPage);
const initialize = vi.mocked(initializeAuth);
const fetchMock = vi.fn();
beforeEach(() => {
  vi.clearAllMocks(); window.location.hash = '';
  global.fetch = fetchMock;
});
test('displays a deployment error instead of offering a nonfunctional sign-in', async () => {
  fetchMock.mockResolvedValue({ ok: false });
  render(<App signInPage />);
  expect(await screen.findByRole('alert')).toHaveTextContent('Cannot load application configuration');
  expect(screen.queryByRole('button', { name: /Sign in/ })).not.toBeInTheDocument();
});
test('uses Microsoft sign-in and reports redirect failures', async () => {
  fetchMock.mockResolvedValue({ ok: true, json: async () => ({}) });
  const signIn = vi.fn().mockRejectedValue(new Error('Sign-in is unavailable.'));
  initialize.mockResolvedValue({ signedIn: false, name: '', signIn, signOut: vi.fn(), token: vi.fn() });
  render(<App signInPage />);
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in with Microsoft' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('Sign-in is unavailable.');
  expect(signIn).toHaveBeenCalledTimes(1);
});
test('offers local username/password sign-in and shows a rejected password', async () => {
  fetchMock.mockResolvedValue({ ok: true, json: async () => ({ mode: 'Local' }) });
  const signIn = vi.fn().mockRejectedValue(new Error('Invalid username or password.'));
  initialize.mockResolvedValue({ mode: 'Local', signedIn: false, name: '', signIn, signOut: vi.fn(), token: async () => '' });
  render(<App signInPage />);
  fireEvent.change(await screen.findByLabelText('Password'), { target: { value: 'synthetic-password' } });
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('Invalid username or password.');
  expect(signIn).toHaveBeenCalledWith('admin', 'synthetic-password');
  expect(screen.queryByRole('button', { name: 'Sign in with Microsoft' })).not.toBeInTheDocument();
});
test('preserves a workspace bookmark when opening sign-in and returning after login', async () => {
  const signIn = vi.fn().mockResolvedValue({ name: 'admin' });
  fetchMock.mockResolvedValue({ ok: true, json: async () => ({ mode: 'Local' }) });
  initialize.mockResolvedValue({ mode: 'Local', signedIn: false, name: '', signIn, signOut: vi.fn(), token: async () => '' });
  window.location.hash = '#work-orders/repair';
  const home = render(<App />);
  await waitFor(() => expect(navigate).toHaveBeenCalledWith('/sign-in#work-orders/repair'));
  expect(screen.queryByLabelText('Password')).not.toBeInTheDocument();
  home.unmount();

  render(<App signInPage />);
  fireEvent.change(await screen.findByLabelText('Password'), { target: { value: 'synthetic-password' } });
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));
  await waitFor(() => expect(navigate).toHaveBeenLastCalledWith('/#work-orders/repair'));
  expect(signIn).toHaveBeenCalledWith('admin', 'synthetic-password');
});
test('returns an already signed-in user from sign-in to the workspace', async () => {
  fetchMock.mockResolvedValue({ ok: true, json: async () => ({}) });
  initialize.mockResolvedValue({ signedIn: true, name: 'admin', signIn: vi.fn(), signOut: vi.fn(), token: vi.fn() });
  render(<App signInPage />);
  await waitFor(() => expect(navigate).toHaveBeenCalledWith('/'));
  expect(screen.queryByLabelText('Password')).not.toBeInTheDocument();
});
test('routes to sign-in after the local session is signed out', async () => {
  fetchMock.mockImplementation(async (url: string) => ({
    ok: true, status: 200, json: async () => url.endsWith('/me') ?
      { id: 'admin', personId: 'person', roles: [{ role: 'Administrator' }] } :
      { items: [], total: 0, page: 1, pageSize: 100 },
  }));
  const signOut = vi.fn().mockResolvedValue(undefined);
  initialize.mockResolvedValue({ mode: 'Local', signedIn: true, name: 'admin', signIn: vi.fn(), signOut, token: async () => '' });
  render(<App />);
  fireEvent.click(await screen.findByRole('button', { name: 'Sign out' }));
  await waitFor(() => expect(navigate).toHaveBeenCalledWith('/sign-in'));
  expect(signOut).toHaveBeenCalledTimes(1);
});
test('keeps entered page state during a workspace refresh and clears it when building changes', async () => {
  fetchMock.mockImplementation(async (url: string) => {
    const data = url === '/config.json' ? {} : url.endsWith('/me') ? {
      id: 'manager', personId: 'person', roles: [{ role: 'BuildingManager', buildingId: 'one' }, { role: 'BuildingManager', buildingId: 'two' }],
    } : url.includes('/buildings?') ? { items: [{ id: 'one', name: 'One' }, { id: 'two', name: 'Two' }], total: 2, page: 1, pageSize: 100 } :
      url.includes('/map') ? { units: [], floors: [], openWorkOrderUnitIds: [], occupiedUnitIds: [] } :
        { items: [], total: 0, page: 1, pageSize: 25 };
    return { ok: true, status: 200, json: async () => data };
  });
  initialize.mockResolvedValue({ signedIn: true, name: 'Synthetic manager', signIn: vi.fn(), signOut: vi.fn(), token: async () => 'synthetic' });
  window.location.hash = '#work-orders';
  render(<App />);
  const title = await screen.findByLabelText('Short title');
  fireEvent.change(title, { target: { value: 'Leaking tap' } });
  fireEvent.click(screen.getByRole('button', { name: 'Refresh' }));
  await waitFor(() => expect(screen.getByLabelText('Short title')).toHaveValue('Leaking tap'));
  fireEvent.change(screen.getByLabelText('Selected building'), { target: { value: 'two' } });
  await waitFor(() => expect(screen.getByLabelText('Short title')).toHaveValue(''));
});
