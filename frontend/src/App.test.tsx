import React from 'react';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import App from './App';
import NotificationsRoute from './app/notifications/page';
import WorkspacePage from './app/[surface]/page';
import SignInPage from './app/sign-in/page';
import WorkOrdersRoute from './app/work-orders/page';
import WorkOrderRoute from './app/work-orders/[id]/page';
import UnitRoute from './app/map/[id]/page';
import { initializeAuth } from './auth';
import { replaceSessionPage } from './session-navigation';
import { platformDashboard } from './test/dashboard-data';
import type { BuildingMap } from './types';
import { WorkspaceLayout } from './workspace-layout';

vi.mock('./auth', () => ({ initializeAuth: vi.fn() }));
vi.mock('next/server', () => ({ connection: vi.fn() }));
vi.mock('./session-navigation', () => ({ replaceSessionPage: vi.fn() }));
const navigate = vi.mocked(replaceSessionPage);
const initialize = vi.mocked(initializeAuth);
const fetchMock = vi.fn();
const renderNotifications = () => NotificationsRoute({ params: Promise.resolve({}), searchParams: Promise.resolve({}) });
const repairId = '20000000-0000-0000-0000-000000000001';
const renderWorkOrders = (buildingId?: string) => WorkOrdersRoute({
  params: Promise.resolve({}), searchParams: Promise.resolve({ buildingId }),
});
const renderRepair = (buildingId?: string) => WorkOrderRoute({
  params: Promise.resolve({ id: repairId }), searchParams: Promise.resolve({ buildingId }),
});
beforeEach(() => {
  vi.clearAllMocks(); window.location.hash = '';
  global.fetch = fetchMock;
});
test('a unit detail bookmark survives sign-in without changing existing workspace destinations', async () => {
  fetchMock.mockImplementation(async () => Response.json({ mode: 'Local' }));
  initialize.mockResolvedValue({ mode: 'Local', signedIn: false, name: '', signIn: vi.fn(), signOut: vi.fn() });
  const view = render(await UnitRoute({
    params: Promise.resolve({ id: repairId }), searchParams: Promise.resolve({ buildingId: 'building' }),
  }));
  await waitFor(() => expect(navigate).toHaveBeenCalledWith(`/sign-in?next=map&buildingId=building&unit=${repairId}`));
  view.unmount();
  initialize.mockResolvedValue({ mode: 'Local', signedIn: true, name: 'manager', signIn: vi.fn(), signOut: vi.fn() });
  render(await SignInPage({ params: Promise.resolve({}), searchParams: Promise.resolve({
    next: 'map', buildingId: 'building', unit: repairId,
  }) }));
  await waitFor(() => expect(navigate).toHaveBeenLastCalledWith(`/map/${repairId}?buildingId=building`));
});
test.each(['configuration', 'session'] as const)('retries a failed %s read before offering sign-in', async failedRead => {
  const config = () => Response.json({ mode: 'Local' });
  fetchMock.mockReset().mockImplementation(async () => config());
  initialize.mockReset().mockResolvedValue({ mode: 'Local', signedIn: false, name: '', signIn: vi.fn(), signOut: vi.fn() });
  if (failedRead === 'configuration') fetchMock.mockResolvedValueOnce(new Response(null, { status: 503 }));
  else initialize.mockRejectedValueOnce(new Error('Cannot check the session.'));
  render(<App signInPage />);
  expect(await screen.findByRole('alert')).toHaveTextContent(
    failedRead === 'configuration' ? 'Cannot load application configuration' : 'Cannot check the session.',
  );
  expect(screen.queryByRole('button', { name: /Sign in/ })).not.toBeInTheDocument();

  const retryResponse = Promise.withResolvers<Response>();
  fetchMock.mockReturnValueOnce(retryResponse.promise);
  fireEvent.click(screen.getByRole('button', { name: 'Retry connection' }));
  expect(screen.getByRole('status')).toHaveTextContent('Connecting...');
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  retryResponse.resolve(config());
  expect(await screen.findByRole('form', { name: 'Sign in' })).toBeVisible();
  expect(screen.queryByRole('button', { name: 'Retry connection' })).not.toBeInTheDocument();
  expect(initialize).toHaveBeenCalledTimes(failedRead === 'configuration' ? 1 : 2);
});
test('uses Microsoft sign-in and reports redirect failures', async () => {
  fetchMock.mockResolvedValue({ ok: true, json: async () => ({}) });
  const signIn = vi.fn().mockRejectedValue(new Error('Sign-in is unavailable.'));
  initialize.mockResolvedValue({ signedIn: false, name: '', signIn, signOut: vi.fn() });
  render(<App signInPage />);
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in with Microsoft' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('Sign-in is unavailable.');
  expect(signIn).toHaveBeenCalledTimes(1);
});
test('offers local username/password sign-in and shows a rejected password', async () => {
  fetchMock.mockResolvedValue({ ok: true, json: async () => ({ mode: 'Local' }) });
  const signIn = vi.fn().mockRejectedValue(new Error('Invalid username or password.'));
  initialize.mockResolvedValue({ mode: 'Local', signedIn: false, name: '', signIn, signOut: vi.fn() });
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
  initialize.mockResolvedValue({ mode: 'Local', signedIn: false, name: '', signIn, signOut: vi.fn() });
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
  initialize.mockResolvedValue({ signedIn: true, name: 'admin', signIn: vi.fn(), signOut: vi.fn() });
  render(<App signInPage />);
  await waitFor(() => expect(navigate).toHaveBeenCalledWith('/'));
  expect(screen.queryByLabelText('Password')).not.toBeInTheDocument();
});
test('workspace keeps a pending building lookup distinct from failure and a confirmed empty list', async () => {
  const pending = Promise.withResolvers<Response>();
  const loadBuildings = vi.fn().mockReturnValueOnce(pending.promise)
    .mockImplementation(async () => Response.json({ items: [], total: 0, pageSize: 100 }));
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/me')) return Response.json({ id: 'resident', personId: 'person', roles: [] });
    if (url.includes('/buildings?')) return loadBuildings();
    if (url.endsWith('/notifications/unread-count')) return Response.json({ count: 0 });
    return Response.json({ items: [], total: 0, pageSize: 25 });
  });
  initialize.mockResolvedValue({ signedIn: true, name: 'Resident', signIn: vi.fn(), signOut: vi.fn() });
  render(await renderNotifications());

  await screen.findByRole('link', { name: 'Notifications' });
  expect(screen.getByText('Loading your workspace...')).toBeVisible();
  expect(screen.queryByRole('option', { name: 'No buildings assigned' })).not.toBeInTheDocument();
  pending.resolve(Response.json({ title: 'Buildings unavailable.' }, { status: 503 }));

  expect(await screen.findByRole('alert')).toHaveTextContent('Buildings unavailable.');
  expect(screen.queryByRole('option', { name: 'No buildings assigned' })).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Retry loading buildings' }));
  expect(await screen.findByRole('option', { name: 'No buildings assigned' })).toBeVisible();
  expect(await screen.findByRole('heading', { name: 'Notifications' })).toBeVisible();
});

test('reports unread notification count failures', async () => {
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/config.json')) return Response.json({});
    if (url.endsWith('/me')) return Response.json({ id: 'resident', personId: 'person', roles: [] });
    if (url.endsWith('/notifications/unread-count'))
      return Response.json({ detail: 'Unread notification count unavailable.' }, { status: 503 });
    return Response.json({ items: [], total: 0, page: 1, pageSize: 100 });
  });
  initialize.mockResolvedValue({ signedIn: true, name: 'Resident', signIn: vi.fn(), signOut: vi.fn() });
  window.location.hash = '#notifications';
  render(<App />);
  expect(await screen.findByRole('alert')).toHaveTextContent('Unread notification count unavailable.');
});
test('routes to sign-in after the local session is signed out', async () => {
  fetchMock.mockImplementation(async (url: string) => ({
    ok: true, status: 200, json: async () => url.endsWith('/me') ?
      { id: 'admin', personId: 'person', roles: [{ role: 'Administrator' }] } : url.includes('/dashboard/administrator') ? platformDashboard :
      url.endsWith('/me/dashboard-layout') ? { layout: { order: [], sizes: {}, hidden: [] }, version: null } :
      { items: [], total: 0, page: 1, pageSize: 100 },
  }));
  const signOut = vi.fn().mockResolvedValue(undefined);
  initialize.mockResolvedValue({ mode: 'Local', signedIn: true, name: 'admin', signIn: vi.fn(), signOut });
  render(<App />);
  const signOutButton = await screen.findByRole('button', { name: 'Sign out' });
  await act(async () => fireEvent.click(signOutButton));
  await waitFor(() => expect(navigate).toHaveBeenCalledWith('/sign-in'));
  expect(signOut).toHaveBeenCalledTimes(1);
});
test.each([
  { route: 'notifications', heading: 'Notifications', Page: renderNotifications, fragment: '' },
  { route: 'work-orders', heading: 'Maintenance', Page: renderWorkOrders, fragment: '' },
  { route: 'work-orders', heading: 'Repair details', Page: renderWorkOrders, fragment: '#work-orders/repair' },
])('returns a signed-out visitor to /$route$fragment after signing in', async ({ route, heading, Page, fragment }) => {
  const signIn = vi.fn().mockResolvedValue({ name: 'admin' });
  fetchMock.mockResolvedValue({ ok: true, json: async () => ({ mode: 'Local' }) });
  initialize.mockResolvedValue({ mode: 'Local', signedIn: false, name: '', signIn, signOut: vi.fn() });
  window.location.hash = fragment;
  const workspace = render(await Page());
  await waitFor(() => expect(navigate).toHaveBeenCalledWith(`/sign-in?next=${route}${fragment}`));
  expect(screen.queryByRole('heading', { name: heading })).not.toBeInTheDocument();
  workspace.unmount();

  render(await SignInPage({ searchParams: Promise.resolve({ next: route }), params: Promise.resolve({}) }));
  fireEvent.change(await screen.findByLabelText('Password'), { target: { value: 'synthetic-password' } });
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));
  await waitFor(() => expect(navigate).toHaveBeenLastCalledWith(`/${route}${fragment}`));
});
test('ignores a sign-in return target outside the fixed workspace routes', async () => {
  fetchMock.mockResolvedValue({ ok: true, json: async () => ({}) });
  initialize.mockResolvedValue({ signedIn: true, name: 'admin', signIn: vi.fn(), signOut: vi.fn() });
  render(await SignInPage({ searchParams: Promise.resolve({ next: '//example.test' }), params: Promise.resolve({}) }));
  await waitFor(() => expect(navigate).toHaveBeenCalledExactlyOnceWith('/'));
});
test('preserves the requested workspace screen for Microsoft sign-in', async () => {
  const signIn = vi.fn().mockResolvedValue(undefined);
  fetchMock.mockResolvedValue(Response.json({ mode: 'Entra' }));
  initialize.mockResolvedValue({ mode: 'Entra', signedIn: false, name: '', signIn, signOut: vi.fn() });
  render(await SignInPage({ params: Promise.resolve({}),
    searchParams: Promise.resolve({ next: 'work-orders', repair: repairId, buildingId: 'two' }) }));
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in with Microsoft' }));
  expect(signIn).toHaveBeenCalledWith(undefined, undefined,
    new URLSearchParams({ next: 'work-orders', repair: repairId, buildingId: 'two' }));
});
test.each([
  ['map', 'unit'],
  ['residents', 'leaseId'],
] as const)('preserves only the validated %s destination for Microsoft sign-in', async (next, hint) => {
  const signIn = vi.fn().mockResolvedValue(undefined);
  fetchMock.mockImplementation(async () => Response.json({ mode: 'Entra' }));
  initialize.mockResolvedValue({ mode: 'Entra', signedIn: false, name: '', signIn, signOut: vi.fn() });
  render(await SignInPage({ params: Promise.resolve({}),
    searchParams: Promise.resolve({ next, unit: repairId, leaseId: repairId, buildingId: 'two' }) }));
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in with Microsoft' }));
  expect(signIn).toHaveBeenCalledWith(undefined, undefined,
    new URLSearchParams({ next, buildingId: 'two', [hint]: repairId }));
});
test.each([
  ['Administrator', 'administration', 'People & access', true],
  ['BuildingManager', 'administration', 'People & access', false],
  ['BuildingManager', 'properties', 'Properties', true],
  ['Resident', 'audit', 'Audit & export', false],
  ['Technician', 'billing', 'Billing', false],
] as const)('uses the role rules for direct navigation as %s to /%s', async (role, route, label, permitted) => {
  const buildingMap: BuildingMap = {
    floors: [{ id: 'floor', name: 'First floor', number: 1, version: 'v1' }],
    units: [], occupiedUnitIds: [], openWorkOrderUnitIds: [], unitStatuses: [],
  };
  fetchMock.mockImplementation(async (url: string) => Response.json(url.endsWith('/me') ?
    { id: 'account', personId: 'person', roles: [{ role, buildingId: 'one' }] } :
    url.includes('/buildings?') ? { items: [{ id: 'one', name: 'One' }], total: 1, page: 1, pageSize: 100 } :
      url.endsWith('/buildings/one/map') ? buildingMap :
        url.endsWith('/notifications/unread-count') ? { count: 0 } : { items: [], total: 0 }));
  initialize.mockResolvedValue({ signedIn: true, name: role, signIn: vi.fn(), signOut: vi.fn() });
  render(await WorkspacePage({ params: Promise.resolve({ surface: route }), searchParams: Promise.resolve({}) }));
  if (permitted) {
    expect(await screen.findByRole('link', { name: label })).toHaveAttribute('aria-current', 'page');
    if (route === 'properties') {
      expect(await screen.findByRole('img', { name: 'First floor unit layout' })).toBeVisible();
    }
    expect(screen.queryByRole('heading', { name: /403/ })).not.toBeInTheDocument();
  } else {
    expect(await screen.findByRole('heading', { name: /403.*Access denied/ })).toBeVisible();
    expect(screen.queryByRole('link', { name: label })).not.toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([url]) => url.includes(`/${route}?`))).toBe(false);
  }
});
test('carries the selected building between the dedicated repair and list routes', async () => {
  const workOrder = {
    id: repairId, title: 'Synthetic leak', status: 'Resolved', priority: 'Normal',
    dueAt: '2026-12-01T10:00:00Z', buildingId: 'two', unitId: 'unit', reportedBy: 'other-resident',
  };
  fetchMock.mockImplementation(async (url: string) => Response.json(url.endsWith('/me') ?
    { id: 'tech', personId: 'person', roles: [{ role: 'Technician', buildingId: 'one' }, { role: 'Technician', buildingId: 'two' }] } : url.includes('/buildings?') ?
      { items: [{ id: 'one', name: 'One' }, { id: 'two', name: 'Two' }], total: 2, page: 1, pageSize: 100 } :
      url.endsWith(`/work-orders/${repairId}`) ? { workOrder, history: [], comments: [], attachments: [] } :
        url.includes('/map') ? { units: [], floors: [] } : { items: [workOrder], total: 1, page: 1, pageSize: 25 }));
  initialize.mockResolvedValue({ signedIn: true, name: 'Technician', signIn: vi.fn(), signOut: vi.fn() });
  const list = render(await renderWorkOrders());

  const building = await screen.findByLabelText('Selected building');
  await screen.findByRole('option', { name: 'Two' });
  fireEvent.change(building, { target: { value: 'two' } });
  const repair = await screen.findByRole('link', { name: 'Synthetic leak' });
  expect(repair).toHaveAttribute('href', `/work-orders/${repairId}?buildingId=two`);
  list.unmount();
  render(await renderRepair('two'));
  expect(await screen.findByRole('heading', { name: 'Synthetic leak' })).toBeVisible();
  expect(screen.getByLabelText('Selected building')).toHaveValue('two');

  expect(screen.getByRole('link', { name: 'Back to maintenance' })).toHaveAttribute('href', '/work-orders?buildingId=two');
});
test('returns a signed-out visitor to a dedicated repair with its building after local sign-in', async () => {
  const signIn = vi.fn().mockResolvedValue({ name: 'admin' });
  fetchMock.mockResolvedValue(Response.json({ mode: 'Local' }));
  initialize.mockResolvedValue({ mode: 'Local', signedIn: false, name: '', signIn, signOut: vi.fn() });
  const detail = render(await renderRepair('two'));
  await waitFor(() => expect(navigate).toHaveBeenCalledWith(`/sign-in?next=work-orders&repair=${repairId}&buildingId=two`));
  expect(fetchMock).not.toHaveBeenCalledWith(`/api/v1/work-orders/${repairId}`, expect.anything());
  detail.unmount();

  fetchMock.mockResolvedValue(Response.json({ mode: 'Local' }));
  render(await SignInPage({ params: Promise.resolve({}),
    searchParams: Promise.resolve({ next: 'work-orders', repair: repairId, buildingId: 'two' }) }));
  fireEvent.change(await screen.findByLabelText('Password'), { target: { value: 'synthetic-password' } });
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));
  await waitFor(() => expect(navigate).toHaveBeenLastCalledWith(`/work-orders/${repairId}?buildingId=two`));
});
test('a direct repair visit respects an API denial and discards an unavailable building', async () => {
  fetchMock.mockImplementation(async (url: string) => url.endsWith(`/work-orders/${repairId}`) ?
    Response.json({ title: 'Access denied.' }, { status: 403 }) : Response.json(url.endsWith('/me') ?
      { id: 'resident', personId: 'person', roles: [] } : url.includes('/buildings?') ?
        { items: [{ id: 'one', name: 'One' }], total: 1, page: 1, pageSize: 100 } :
        url.includes('/map') ? { units: [], floors: [] } : { count: 0 }));
  initialize.mockResolvedValue({ signedIn: true, name: 'Resident', signIn: vi.fn(), signOut: vi.fn() });
  render(await renderRepair('unavailable'));

  expect(await screen.findByRole('alert')).toHaveTextContent('Access denied.');
  expect(screen.getByLabelText('Selected building')).toHaveValue('one');
  expect(fetchMock.mock.calls.some(([url]) => url.includes('/internal-notes'))).toBe(false);
});
test.each(['/', '/notifications'])('keeps inbox and destination links working from %s', async path => {
  const notifications = { items: [
    { id: 'notice-1', kind: 'work_order.created', resourceId: repairId, read: false, at: '2026-12-01T10:00:00Z' },
    { id: 'notice-2', kind: 'statement.issued', resourceId: 'statement', read: true, at: '2026-12-01T10:00:00Z' },
    { id: 'notice-3', kind: 'lease.expiring', resourceId: repairId, read: true, at: '2026-12-01T10:00:00Z' },
  ], total: 3, page: 1, pageSize: 25 };
  fetchMock.mockImplementation(async (url: string) => Response.json(url.endsWith('/me') ?
    { id: 'resident', personId: 'person', roles: [] } : url.endsWith('/notifications/unread-count') ?
      { count: 1 } : url.startsWith('/api/v1/notifications?') ? notifications :
        { items: [], total: 0, page: 1, pageSize: 100 }));
  initialize.mockResolvedValue({ signedIn: true, name: 'Resident', signIn: vi.fn(), signOut: vi.fn() });
  if (path === '/') window.location.hash = '#notifications';
  render(path === '/' ? <App /> : await renderNotifications());

  expect(await screen.findByRole('heading', { name: 'Notifications' })).toBeVisible();
  const inbox = await screen.findByRole('link', { name: 'Notifications, 1 unread' });
  expect(inbox).toHaveAttribute('href', '/notifications');
  expect(inbox).toHaveAttribute('aria-current', 'page');
  expect(await screen.findByRole('link', { name: 'Open repair' })).toHaveAttribute('href', `/work-orders/${repairId}`);
  expect(screen.getByRole('link', { name: 'View statements' })).toHaveAttribute('href', '/billing');
  expect(screen.getByRole('link', { name: 'View lease' })).toHaveAttribute('href', `/residents?leaseId=${repairId}`);
});

test.each([true, false])('opens exact lease details only when authorized (%s)', async authorized => {
  const pending = Promise.withResolvers<Response>();
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith(`/leases/${repairId}`)) return pending.promise;
    if (url.endsWith('/me')) return Response.json({ id: 'resident', roles: [
      { role: 'Resident', buildingId: 'one' }, { role: 'Resident', buildingId: 'two' },
    ] });
    if (url.includes('/buildings?')) return Response.json({
      items: [{ id: 'one', name: 'One' }, { id: 'two', name: 'Two' }], total: 2,
    });
    return Response.json({ count: 0 });
  });
  initialize.mockResolvedValue({ signedIn: true, name: 'Resident', signIn: vi.fn(), signOut: vi.fn() });
  render(await WorkspacePage({ params: Promise.resolve({ surface: 'residents' }),
    searchParams: Promise.resolve({ buildingId: 'one', leaseId: repairId }) }));
  expect(await screen.findByText('Loading lease...')).toBeVisible();
  pending.resolve(authorized ? Response.json({
    id: repairId, buildingId: 'two', unitNumber: '1A', from: '2026-12-01', until: '2027-01-01',
  }) : Response.json({ title: 'Not found' }, { status: 404 }));
  if (authorized) {
    expect(await screen.findByRole('heading', { name: 'Lease for unit 1A' })).toBeVisible();
    expect(screen.getByLabelText('Selected building')).toHaveValue('two');
    expect(screen.getByText('2027-01-01')).toBeVisible();
  } else {
    expect(await screen.findByRole('heading', { name: /404.*Page not found/ })).toBeVisible();
    expect(screen.queryByText('Building: Two')).not.toBeInTheDocument();
  }
});

test('retains the authorized lease building when navigating to its list in the mounted workspace', async () => {
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith(`/leases/${repairId}`)) return Response.json({
      id: repairId, buildingId: 'two', unitNumber: '1A', from: '2026-12-01', until: '2027-01-01',
    });
    if (url.endsWith('/me')) return Response.json({ id: 'resident', roles: [
      { role: 'Resident', buildingId: 'one' }, { role: 'Resident', buildingId: 'two' },
    ] });
    if (url.includes('/buildings?')) return Response.json({
      items: [{ id: 'one', name: 'One' }, { id: 'two', name: 'Two' }], total: 2,
    });
    if (url.endsWith('/map')) return Response.json({ floors: [], units: [] });
    return Response.json({ items: [], total: 0, count: 0 });
  });
  initialize.mockResolvedValue({ signedIn: true, name: 'Resident', signIn: vi.fn(), signOut: vi.fn() });
  const params = Promise.resolve({ surface: 'residents' });
  const { rerender } = render(await WorkspacePage({ params,
    searchParams: Promise.resolve({ buildingId: 'one', leaseId: repairId }) }));
  const list = await screen.findByRole('link', { name: 'View all leases in this building' });
  expect(list).toHaveAttribute('href', '/residents?buildingId=two');
  rerender(await WorkspacePage({ params, searchParams: Promise.resolve({ buildingId: 'two' }) }));
  expect(await screen.findByRole('heading', { name: 'Residents & leases' })).toBeVisible();
  expect(screen.getByLabelText('Selected building')).toHaveValue('two');
  await waitFor(() => expect(fetchMock.mock.calls.some(([url]) => url.includes('/buildings/two/residents?'))).toBe(true));
  expect(fetchMock.mock.calls.some(([url]) => url.includes('/buildings/one/residents?'))).toBe(false);
});

test('preserves the lease-detail destination through local sign-in', async () => {
  const signIn = vi.fn().mockResolvedValue({ name: 'resident' });
  fetchMock.mockImplementation(async () => Response.json({ mode: 'Local' }));
  initialize.mockResolvedValue({ mode: 'Local', signedIn: false, name: '', signIn, signOut: vi.fn() });
  const detail = render(await WorkspacePage({ params: Promise.resolve({ surface: 'residents' }),
    searchParams: Promise.resolve({ leaseId: repairId }) }));
  await waitFor(() => expect(navigate).toHaveBeenCalledWith(`/sign-in?next=residents&leaseId=${repairId}`));
  detail.unmount();
  render(await SignInPage({ params: Promise.resolve({}),
    searchParams: Promise.resolve({ next: 'residents', leaseId: repairId }) }));
  fireEvent.change(await screen.findByLabelText('Password'), { target: { value: 'synthetic-password' } });
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));
  await waitFor(() => expect(navigate).toHaveBeenLastCalledWith(`/residents?leaseId=${repairId}`));
});

test('shows inbox loading and errors, then retries into the empty state', async () => {
  const initialPage = Promise.withResolvers<Response>();
  const list = vi.fn().mockReturnValueOnce(initialPage.promise)
    .mockImplementation(() => Promise.resolve(Response.json({ items: [], total: 0, page: 1, pageSize: 25 })));
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/me')) return Response.json({ id: 'resident', personId: 'person', roles: [] });
    if (url.endsWith('/notifications/unread-count')) return Response.json({ count: 0 });
    if (url.startsWith('/api/v1/notifications?')) return list(url);
    return Response.json({ items: [], total: 0, page: 1, pageSize: 100 });
  });
  initialize.mockResolvedValue({ signedIn: true, name: 'Resident', signIn: vi.fn(), signOut: vi.fn() });
  render(<WorkspaceLayout>{await renderNotifications()}</WorkspaceLayout>);

  expect(await screen.findByText('Loading...', { exact: true })).toBeVisible();
  expect(screen.queryByText('No records found.')).not.toBeInTheDocument();
  initialPage.resolve(Response.json({ title: 'Inbox is unavailable.' }, { status: 503 }));
  expect(await screen.findByRole('alert')).toHaveTextContent('Inbox is unavailable.');
  expect(screen.queryByText('No records found.')).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Refresh inbox' }));
  expect(await screen.findByText('No records found.')).toBeVisible();
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  expect(list.mock.calls).toEqual([
    ['/api/v1/notifications?page=1&pageSize=25'],
    ['/api/v1/notifications?page=1&pageSize=25'],
  ]);
});

test.each(['sign out', 'expire'])('reuses notifications on route return but clears them on %s', async action => {
  let account = 'resident';
  let kind = 'first.notice';
  const list = vi.fn(() => Response.json({
    items: [{ id: 'notice', kind, resourceId: 'record', read: false, at: '2026-12-01T10:00:00Z' }],
    total: 1, page: 1, pageSize: 25,
  }));
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/me')) return Response.json({ id: account, personId: 'person', roles: [] });
    if (url.endsWith('/notifications/unread-count')) return Response.json({ count: account === 'resident' ? 1 : 2 });
    if (url.startsWith('/api/v1/notifications?')) return list();
    return Response.json({ items: [], total: 0, page: 1, pageSize: 100 });
  });
  initialize.mockResolvedValue({ signedIn: true, name: 'Resident', signIn: vi.fn(), signOut: vi.fn().mockResolvedValue(undefined) });
  const inbox = (key: string) => <WorkspaceLayout><App key={key} workspacePath="/notifications" /></WorkspaceLayout>;
  const { rerender } = render(inbox('first'));
  await screen.findByRole('heading', { name: 'first notice' });
  await screen.findByRole('link', { name: 'Notifications, 1 unread' });
  rerender(inbox('return'));
  await screen.findByRole('heading', { name: 'first notice' });
  expect(list).toHaveBeenCalledTimes(1);
  expect(fetchMock.mock.calls.filter(([url]) => url.endsWith('/notifications/unread-count'))).toHaveLength(1);

  if (action === 'sign out') fireEvent.click(screen.getByRole('button', { name: 'Sign out' }));
  else act(() => window.dispatchEvent(new Event('buildingops:session-expired')));
  await waitFor(() => expect(navigate).toHaveBeenCalledWith(
    action === 'expire' ? '/sign-in?next=notifications&expired=1' : '/sign-in?next=notifications',
  ));
  kind = 'fresh.notice';
  rerender(inbox('new-session'));
  await screen.findByRole('heading', { name: 'fresh notice' });
  expect(list).toHaveBeenCalledTimes(2);

  account = 'other';
  kind = 'other.notice';
  rerender(inbox('other-account'));
  await screen.findByRole('heading', { name: 'other notice' });
  await screen.findByRole('link', { name: 'Notifications, 2 unread' });
  expect(list).toHaveBeenCalledTimes(3);
});

test('notification read updates before confirmation and rolls back on failure, then retries', async () => {
  const pending = Promise.withResolvers<Response>();
  const save = vi.fn().mockReturnValueOnce(pending.promise).mockImplementation(async () => {
    read = true;
    return new Response(null, { status: 204 });
  });
  let read = false;
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/me')) return Response.json({ id: 'resident', personId: 'person', roles: [] });
    if (url.endsWith('/auth/csrf')) return Response.json({ token: 'test-csrf' });
    if (url.endsWith('/notifications/unread-count')) return Response.json({ count: read ? 0 : 1 });
    if (url.endsWith('/notifications/notice/read')) return save();
    const items = url.includes('/notifications?') ?
      [{ id: 'notice', kind: 'statement.issued', resourceId: 'statement', at: '2026-12-01T10:00:00Z', read }] : [];
    return Response.json({ items, total: items.length, pageSize: 25 });
  });
  initialize.mockResolvedValue({ signedIn: true, name: 'Resident', signIn: vi.fn(), signOut: vi.fn() });
  render(<WorkspaceLayout>{await renderNotifications()}</WorkspaceLayout>);

  await screen.findByRole('link', { name: 'Notifications, 1 unread' });
  fireEvent.click(await screen.findByRole('button', { name: 'Mark as read' }));
  const optimisticButton = await screen.findByRole('button', { name: 'Mark as unread' });
  expect(optimisticButton).toBeDisabled();
  expect(screen.getByRole('button', { name: 'Mark all as read' })).toBeDisabled();
  expect(screen.getByRole('link', { name: 'Notifications, 1 unread' })).toBeVisible();
  await waitFor(() => expect(save).toHaveBeenCalledTimes(1));
  pending.resolve(Response.json({ title: 'Notification could not be updated.' }, { status: 503 }));

  expect(await screen.findByRole('alert')).toHaveTextContent('Notification could not be updated.');
  const restored = await screen.findByRole('button', { name: 'Mark as read' });
  expect(restored).toBeEnabled();
  fireEvent.click(restored);
  expect(await screen.findByRole('link', { name: 'Notifications' })).toBeVisible();
  await waitFor(() => expect(screen.getByRole('button', { name: 'Mark as unread' })).toBeEnabled());
  expect(save).toHaveBeenCalledTimes(2);
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
});

test('marks notifications read or unread and clears all unread notifications', async () => {
  const notifications = [
    { id: 'notice-1', kind: 'statement.issued', resourceId: 'statement-1', read: true, at: '2026-12-01T11:00:00Z' },
    { id: 'notice-2', kind: 'work_order.updated', resourceId: 'repair-1', read: false, at: '2026-12-01T10:00:00Z' },
  ];
  let unreadCount = 1;
  fetchMock.mockImplementation(async (url: string, init?: RequestInit) => {
    if (url.endsWith('/config.json')) return Response.json({});
    if (url.endsWith('/auth/csrf')) return Response.json({ token: 'synthetic-csrf-token' });
    if (url.endsWith('/me')) return Response.json({ id: 'resident', personId: 'person', roles: [] });
    if (url.endsWith('/notifications/unread-count')) return Response.json({ count: unreadCount });
    if (url.startsWith('/api/v1/notifications?')) return Response.json({
      items: notifications, total: notifications.length, page: 1, pageSize: 25,
    });
    if (url.endsWith('/notifications/notice-1/unread') && init?.method === 'POST') {
      notifications[0].read = false; unreadCount++;
      return new Response(null, { status: 204 });
    }
    if (url.endsWith('/notifications/notice-1/read') && init?.method === 'POST') {
      notifications[0].read = true; unreadCount--;
      return new Response(null, { status: 204 });
    }
    if (url.endsWith('/notifications/read-all') && init?.method === 'POST') {
      notifications.forEach(notification => { notification.read = true; });
      unreadCount = 0;
      return new Response(null, { status: 204 });
    }
    return Response.json({ items: [], total: 0, page: 1, pageSize: 100 });
  });
  initialize.mockResolvedValue({ signedIn: true, name: 'Resident', signIn: vi.fn(), signOut: vi.fn() });
  render(<WorkspaceLayout>{await renderNotifications()}</WorkspaceLayout>);

  async function statementButton(name: string) {
    const heading = await screen.findByRole('heading', { name: 'statement issued' });
    const card = heading.closest('article');
    if (!(card instanceof HTMLElement)) throw new Error('Statement notification card was not rendered.');
    return within(card).getByRole('button', { name });
  }
  fireEvent.click(await statementButton('Mark as unread'));
  expect(await screen.findByRole('link', { name: 'Notifications, 2 unread' })).toBeVisible();
  fireEvent.click(await statementButton('Mark as read'));
  expect(await screen.findByRole('link', { name: 'Notifications, 1 unread' })).toBeVisible();
  fireEvent.click(screen.getByRole('button', { name: 'Mark all as read' }));
  expect(await screen.findByRole('link', { name: 'Notifications' })).toBeVisible();
  expect(screen.getByRole('button', { name: 'Mark all as read' })).toBeDisabled();
});
test('keeps entered page state during a workspace refresh and clears it when building changes', async () => {
  fetchMock.mockImplementation(async (url: string) => {
    const data = url === '/config.json' ? {} : url.endsWith('/me') ? {
      id: 'manager', personId: 'person', roles: [{ role: 'BuildingManager', buildingId: 'one' }, { role: 'BuildingManager', buildingId: 'two' }],
    } : url.includes('/buildings?') ? { items: [{ id: 'one', name: 'One' }, { id: 'two', name: 'Two' }], total: 2, page: 1, pageSize: 100 } :
      url.endsWith('/maintenance-categories') ? [] :
      url.includes('/map') ? { units: [], floors: [], openWorkOrderUnitIds: [], occupiedUnitIds: [], unitStatuses: [] } :
        { items: [], total: 0, page: 1, pageSize: 25 };
    return { ok: true, status: 200, json: async () => data };
  });
  initialize.mockResolvedValue({ signedIn: true, name: 'Synthetic manager', signIn: vi.fn(), signOut: vi.fn() });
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
      { id: 'admin', personId: 'person', roles: [{ role: 'Administrator' }] } : url.includes('/dashboard/administrator') ? platformDashboard :
      { items: [], total: 0, page: 1, pageSize: 100 },
  }));
  initialize.mockResolvedValue({ mode: 'Local', signedIn: true, name: 'Test', signIn: vi.fn(), signOut: vi.fn() });
  render(<App />);
  await screen.findByRole('button', { name: 'Sign out' });
  act(() => { window.dispatchEvent(new Event('buildingops:session-expired')); });
  expect(await screen.findByRole('alert')).toHaveTextContent('Your session expired. Sign in again.');
  await waitFor(() => expect(navigate).toHaveBeenCalledWith('/sign-in?expired=1'));
  expect(screen.queryByLabelText('Password')).not.toBeInTheDocument();
  expect(screen.queryByRole('navigation')).not.toBeInTheDocument();
});
test('the sign-in route retains the session expiration explanation after navigation', async () => {
  fetchMock.mockResolvedValue({ ok: true, json: async () => ({ mode: 'Local' }) });
  initialize.mockResolvedValue({ mode: 'Local', signedIn: false, name: '', signIn: vi.fn(), signOut: vi.fn() });
  render(await SignInPage({ searchParams: Promise.resolve({ expired: '1' }), params: Promise.resolve({}) }));
  expect(await screen.findByLabelText('Password')).toBeInTheDocument();
  expect(screen.getByRole('alert')).toHaveTextContent('Your session expired. Sign in again.');
});
test.each(['Resident', 'Technician'])('%s navigation hides property management and blocks its direct route', async role => {
  fetchMock.mockImplementation(async (url: string) => ({
    ok: true, status: 200, json: async () => url.endsWith('/me') ?
      { id: 'account', personId: 'person', roles: [{ role, buildingId: 'building' }] } :
      url.includes('/buildings?') ? { items: [{ id: 'building', name: 'Own building' }], total: 1 } :
        { items: [], total: 0 },
  }));
  initialize.mockResolvedValue({ signedIn: true, name: `Synthetic ${role}`, signIn: vi.fn(), signOut: vi.fn() });
  window.location.hash = '#properties';
  render(<App />);
  expect(await screen.findByRole('alert')).toHaveTextContent('Your role does not have access to this page.');
  expect(screen.queryByRole('link', { name: 'Properties' })).not.toBeInTheDocument();
  expect(await screen.findByRole('link', { name: 'Floor map' })).toHaveAttribute('href', '/map?buildingId=building');
  expect(fetchMock.mock.calls.some(([url]) => url.endsWith('/map'))).toBe(false);
});
