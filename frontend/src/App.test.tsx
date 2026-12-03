import React from 'react';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import App from './App';
import { initializeAuth } from './auth';

jest.mock('./auth', () => ({ initializeAuth: jest.fn() }));
const initialize = initializeAuth as jest.MockedFunction<typeof initializeAuth>;
const fetchMock = jest.fn();
beforeEach(() => {
  jest.clearAllMocks(); window.location.hash = '';
  global.fetch = fetchMock;
});
test('displays a deployment error instead of offering a nonfunctional sign-in', async () => {
  fetchMock.mockResolvedValue({ ok: false });
  render(<App />);
  expect(await screen.findByRole('alert')).toHaveTextContent('Cannot load application configuration');
  expect(screen.queryByRole('button', { name: /Sign in/ })).not.toBeInTheDocument();
});
test('uses Microsoft sign-in and reports redirect failures', async () => {
  fetchMock.mockResolvedValue({ ok: true, json: async () => ({}) });
  const signIn = jest.fn().mockRejectedValue(new Error('Sign-in is unavailable.'));
  initialize.mockResolvedValue({ signedIn: false, name: '', signIn, signOut: jest.fn() });
  render(<App />);
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in with Microsoft' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('Sign-in is unavailable.');
  expect(signIn).toHaveBeenCalledTimes(1);
});
test('offers local username/password sign-in and shows a rejected password', async () => {
  fetchMock.mockResolvedValue({ ok: true, json: async () => ({ mode: 'Local' }) });
  const signIn = jest.fn().mockRejectedValue(new Error('Invalid username or password.'));
  initialize.mockResolvedValue({ mode: 'Local', signedIn: false, name: '', signIn, signOut: jest.fn() });
  render(<App />);
  fireEvent.change(await screen.findByLabelText('Password'), { target: { value: 'synthetic-password' } });
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('Invalid username or password.');
  expect(signIn).toHaveBeenCalledWith('admin', 'synthetic-password');
  expect(screen.queryByRole('button', { name: 'Sign in with Microsoft' })).not.toBeInTheDocument();
});
test('local sign-in and sign-out update the workspace across repeated sessions', async () => {
  fetchMock.mockImplementation(async (url: string) => ({
    ok: true, status: 200, json: async () => url.endsWith('/me') ?
      { id: 'admin', personId: 'person', roles: [{ role: 'Administrator' }] } :
      { items: [], total: 0, page: 1, pageSize: 100 },
  }));
  const signIn = jest.fn().mockResolvedValue({ name: 'admin' });
  const signOut = jest.fn().mockResolvedValue(undefined);
  initialize.mockResolvedValue({ mode: 'Local', signedIn: false, name: '', signIn, signOut });
  render(<App />);
  for (let i = 0; i < 2; i++) {
    fireEvent.change(await screen.findByLabelText('Password'), { target: { value: 'synthetic-password' } });
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Sign out' }));
    await screen.findByLabelText('Password');
  }
  expect(signIn).toHaveBeenCalledTimes(2);
  expect(signOut).toHaveBeenCalledTimes(2);
});
test('keeps entered page state during a workspace refresh and clears it when building changes', async () => {
  fetchMock.mockImplementation(async (url: string) => {
    const data = url === '/config.json' ? {} : url.endsWith('/me') ? {
      id: 'manager', personId: 'person', roles: [{ role: 'BuildingManager', buildingId: 'one' }, { role: 'BuildingManager', buildingId: 'two' }],
    } : url.includes('/buildings?') ? { items: [{ id: 'one', name: 'One' }, { id: 'two', name: 'Two' }], total: 2, page: 1, pageSize: 100 } :
      url.endsWith('/maintenance-categories') ? [] :
      url.includes('/map') ? { units: [], floors: [], openWorkOrderUnitIds: [], occupiedUnitIds: [] } :
        { items: [], total: 0, page: 1, pageSize: 25 };
    return { ok: true, status: 200, json: async () => data };
  });
  initialize.mockResolvedValue({ signedIn: true, name: 'Synthetic manager', signIn: jest.fn(), signOut: jest.fn() });
  window.location.hash = '#work-orders';
  render(<App />);
  const title = await screen.findByLabelText('Short title');
  fireEvent.change(title, { target: { value: 'Leaking tap' } });
  fireEvent.click(screen.getByRole('button', { name: 'Refresh' }));
  await waitFor(() => expect(screen.getByLabelText('Short title')).toHaveValue('Leaking tap'));
  fireEvent.change(screen.getByLabelText('Selected building'), { target: { value: 'two' } });
  await waitFor(() => expect(screen.getByLabelText('Short title')).toHaveValue(''));
});
test('session expiration removes protected screens and explains that sign-in is required', async () => {
  fetchMock.mockImplementation(async (url: string) => ({
    ok: true, status: 200, json: async () => url.endsWith('/me') ?
      { id: 'admin', personId: 'person', roles: [{ role: 'Administrator' }] } :
      { items: [], total: 0, page: 1, pageSize: 100 },
  }));
  initialize.mockResolvedValue({ mode: 'Local', signedIn: true, name: 'Test', signIn: jest.fn(), signOut: jest.fn() });
  render(<App />);
  await screen.findByRole('button', { name: 'Sign out' });
  act(() => { window.dispatchEvent(new Event('buildingops:session-expired')); });
  expect(await screen.findByRole('alert')).toHaveTextContent('Your session expired. Sign in again.');
  expect(screen.getByLabelText('Password')).toBeInTheDocument();
  expect(screen.queryByRole('navigation')).not.toBeInTheDocument();
});
test.each(['Resident', 'Technician'])('%s navigation hides property management and blocks its direct route', async role => {
  fetchMock.mockImplementation(async (url: string) => ({
    ok: true, status: 200, json: async () => url.endsWith('/me') ?
      { id: 'account', personId: 'person', roles: [{ role, buildingId: 'building' }] } :
      url.includes('/buildings?') ? { items: [{ id: 'building', name: 'Own building' }], total: 1 } :
        { items: [], total: 0 },
  }));
  initialize.mockResolvedValue({ signedIn: true, name: `Synthetic ${role}`, signIn: jest.fn(), signOut: jest.fn() });
  window.location.hash = '#properties';
  render(<App />);
  expect(await screen.findByRole('alert')).toHaveTextContent('Your role does not have access to this page.');
  expect(screen.queryByRole('link', { name: 'Properties' })).not.toBeInTheDocument();
  expect(await screen.findByRole('link', { name: 'Floor map' })).toHaveAttribute('href', '#map');
  expect(fetchMock.mock.calls.some(([url]) => url.endsWith('/map'))).toBe(false);
});
