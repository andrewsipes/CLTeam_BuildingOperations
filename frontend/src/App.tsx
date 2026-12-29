'use client';

import { read, type DownloadPath } from './workspace-api';
import React, { useCallback, useContext, useEffect, useLayoutEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { initializeAuth, Auth } from './auth';
import { ApiError, request, download } from './api';
import { all, Application, canVisit, permits } from './context';
import { Building, RuntimeConfig } from './types';
import { ActionForm, ErrorMessage, Field, useLoad } from './ui';
import { PropertiesPage, BuildingMapPage, ResidentsPage, AnnouncementsPage, NotificationsPage, AdministrationPage, AuditPage, SettingsPage } from './pages';
import { DashboardPage } from './dashboard';
import { MaintenancePage, WorkOrderPage } from './maintenance';
import { BillingPage } from './billing';
import { replaceSessionPage } from './session-navigation';
import { isWorkspaceScreen, microsoftReturnQuery, signInQuery, workspaceScreens, workspaceUrl, type WorkspacePath } from './workspace-navigation';
import { WorkspaceLayoutContext } from './workspace-layout';
import { RouteStatus } from './route-status';
import { LeaseDocument } from './lease-document';
import { unitHref } from './floor-map';

function App({ signInPage = false, workspacePath = '/', sessionExpired = false, workOrderId, initialBuildingId, unitId, leaseId }: {
  signInPage?: boolean; workspacePath?: WorkspacePath; sessionExpired?: boolean;
  workOrderId?: string; initialBuildingId?: string; unitId?: string; leaseId?: string;
}) {
  const [auth, setAuth] = useState<Auth>();
  const [startupError, setStartupError] = useState<unknown>();
  const [startupAttempt, setStartupAttempt] = useState(0);
  const [expiredSession, setExpiredSession] = useState(sessionExpired);
  const [error, setError] = useState<unknown>(() => sessionExpired ? new Error('Your session expired. Sign in again.') : undefined);
  const clearSessionData = useContext(WorkspaceLayoutContext)?.clearSessionData;
  useEffect(() => {
    const expired = () => {
      clearSessionData?.();
      setAuth(current => current ? { ...current, signedIn: false, name: '' } : current);
      setExpiredSession(true);
      setError(new Error('Your session expired. Sign in again.'));
    };
    window.addEventListener('buildingops:session-expired', expired);
    return () => window.removeEventListener('buildingops:session-expired', expired);
  }, [clearSessionData]);
  useEffect(() => {
    let active = true;
    async function initialize() {
      const response = await fetch('/config.json', { cache: 'no-store' });
      if (!response.ok) throw new Error('Cannot load application configuration. Check the deployment.');
      const config: RuntimeConfig = await response.json();
      const value = await initializeAuth(config);
      if (active) {
        if (!value.signedIn) clearSessionData?.();
        setAuth(value);
      }
    }
    initialize().catch(reason => { if (active) setStartupError(reason); });
    return () => { active = false; };
  }, [clearSessionData, startupAttempt]);
  const redirect = auth && auth.signedIn === signInPage;
  useEffect(() => {
    if (!redirect) return;
    const hash = window.location.hash;
    const fragment = workspacePath === '/' ||
      (workspacePath === '/work-orders' && !workOrderId && hash.startsWith('#work-orders/')) ? hash : '';
    const query = signInQuery(workspacePath, initialBuildingId, workOrderId, leaseId);
    if (workspacePath === '/map' && unitId) query.set('unit', unitId);
    if (expiredSession) query.set('expired', '1');
    const signInPath = `/sign-in${query.size ? `?${query}` : ''}`;
    const destination = workspacePath === '/map' && unitId ? unitHref(initialBuildingId ?? '', unitId) :
      workspaceUrl(workspacePath, initialBuildingId, workOrderId, leaseId);
    replaceSessionPage(`${signInPage ? destination : signInPath}${fragment}`);
  }, [redirect, signInPage, workspacePath, expiredSession, workOrderId, initialBuildingId, unitId, leaseId]);

  if (!signInPage && auth?.signedIn) {
    return <Workspace auth={auth} workspacePath={workspacePath} workOrderId={workOrderId} initialBuildingId={initialBuildingId} unitId={unitId} leaseId={leaseId}
      onSignedOut={() => {
        clearSessionData?.();
        setAuth({ ...auth, signedIn: false, name: '' });
      }} />;
  }

  return <main className="mx-auto my-[10vh] max-w-[38rem] rounded-2xl bg-white px-8 py-12 text-center shadow-[0_12px_40px_#19374612]">
    <div className="mx-auto mb-6 grid size-16 place-items-center rounded-2xl bg-[var(--accent)] text-[1.4rem] font-extrabold text-white">BO</div><h1>Building Operations</h1>
    <p>One place for your buildings, repairs, residents, and statements.</p>
    <ErrorMessage error={error} />
    <ErrorMessage error={startupError} />
    {!!startupError && <button type="button" onClick={() => {
      setStartupError(undefined);
      setStartupAttempt(attempt => attempt + 1);
    }}>Retry connection</button>}
    {(!auth || redirect) && !startupError && <p role="status">Connecting...</p>}
    {signInPage && auth && !auth.signedIn && (auth.mode === 'Local' ? <ActionForm title="Sign in" submit="Sign in" onSubmit={async form => {
      const session = await auth.signIn(String(form.get('userName')), String(form.get('password')));
      setAuth({ ...auth, signedIn: true, name: session?.name || auth.name }); setError(undefined);
    }}>
      <Field label="Username"><input name="userName" autoComplete="username" required maxLength={64} defaultValue="admin" /></Field>
      <Field label="Password"><input name="password" type="password" autoComplete="current-password" required maxLength={128} /></Field>
    </ActionForm> : <button className="primary" onClick={() => {
      const target = microsoftReturnQuery(workspacePath, initialBuildingId, workOrderId, window.location.hash, leaseId);
      if (workspacePath === '/map' && unitId) target.set('unit', unitId);
      auth.signIn(undefined, undefined, target).catch(setError);
    }}>Sign in with Microsoft</button>)}
    <p className="muted">Access is based on your assigned role and building.</p>
  </main>;
}

function Workspace({ auth, onSignedOut, workspacePath, workOrderId, initialBuildingId, unitId, leaseId }: {
  auth: Auth; onSignedOut: () => void; workspacePath: WorkspacePath;
  workOrderId?: string; initialBuildingId?: string; unitId?: string; leaseId?: string;
}) {
  const [revision, setRevision] = useState(0);
  const [selection, setSelection] = useState<{ buildings?: Building[]; id: string }>({ id: initialBuildingId ?? '' });
  const [legacyRoute, setLegacyRoute] = useState(() => window.location.hash.slice(1) || 'dashboard');
  const route = workOrderId ? `work-orders/${workOrderId}` : workspacePath === '/' ||
    (workspacePath === '/work-orders' && legacyRoute.startsWith('work-orders/'))
    ? legacyRoute : workspacePath.slice(1);
  const [error, setError] = useState<unknown>();
  const saveFile = useCallback((path: DownloadPath, name: string) => download(path, name), []);
  const sharedLayout = useContext(WorkspaceLayoutContext);
  const cache = sharedLayout?.cache;
  const refresh = useCallback(() => {
    cache?.clear();
    setRevision(r => r + 1);
  }, [cache]);
  const profile = useLoad(() => read(request, '/me'), [revision], true);
  const buildings = useLoad(() => all(request, '/buildings'), [revision], true);
  const accountId = profile.data?.id;
  const scope = profile.data && buildings.data ? JSON.stringify([
    profile.data.id,
    profile.data.roles.map(grant => `${grant.role}:${grant.buildingId ?? ''}`).sort(),
    buildings.data.map(building => building.id).sort(),
  ]) : undefined;
  useLayoutEffect(() => {
    if (scope || profile.error || buildings.error) cache?.activate(scope);
  }, [cache, scope, profile.error, buildings.error]);
  const api = useMemo(() => scope && cache ? cache.forScope(scope, request) : request, [scope, cache]);
  const lease = useLoad(() => scope && leaseId ? read(api, `/leases/${leaseId}`) : Promise.resolve(undefined),
    [api, scope, leaseId, revision]);
  const notificationCount = useLoad(() => scope ? read(api, '/notifications/unread-count') : Promise.resolve(undefined),
    [api, scope, revision]);
  const setBadge = sharedLayout?.setBadge;
  const currentUnreadCount = notificationCount.data?.count;
  useEffect(() => {
    if (accountId && currentUnreadCount !== undefined) setBadge?.({ accountId, count: currentUnreadCount });
  }, [accountId, currentUnreadCount, setBadge]);
  const badge = sharedLayout?.badge;
  const unreadCount = currentUnreadCount ?? (badge?.accountId === accountId ? badge?.count : undefined) ?? 0;
  const leaseBuildingId = leaseId ? lease.data?.buildingId : undefined;
  let selectedBuildingId = leaseBuildingId ?? selection.id;
  if (profile.data && (selection.buildings !== buildings.data || selectedBuildingId !== selection.id)) {
    if (!leaseBuildingId && buildings.data && !(selectedBuildingId === '' && permits(profile.data, 'Administrator')) &&
        !buildings.data.some(b => b.id === selectedBuildingId)) {
      selectedBuildingId = buildings.data[0]?.id ?? '';
    }
    setSelection({ buildings: buildings.data, id: selectedBuildingId });
  }
  const buildingId = leaseId ? leaseBuildingId ?? '' : selectedBuildingId;
  useEffect(() => {
    if ((workspacePath !== '/' && workspacePath !== '/work-orders') || workOrderId) return;
    const change = () => setLegacyRoute(window.location.hash.slice(1) || 'dashboard');
    window.addEventListener('hashchange', change);
    return () => window.removeEventListener('hashchange', change);
  }, [workspacePath, workOrderId]);
  const links = Object.entries(workspaceScreens).filter(
    ([page]) => isWorkspaceScreen(page) && profile.data && canVisit(profile.data, page, buildingId),
  );
  const page = route.split('/')[0];
  const allowed = !!profile.data && isWorkspaceScreen(page) && canVisit(profile.data, page, buildingId);
  const profileDenied = profile.error instanceof ApiError && profile.error.status === 403;
  return <div className="workspace">
    <a className="skip-link" href="#main-content" onClick={event => {
      event.preventDefault(); document.getElementById('main-content')?.focus();
    }}>Skip to content</a>
    <aside><div className="brand">BO <span>Building Operations</span></div>
      <nav aria-label="Main navigation">{links.map(([key, label]) => isWorkspaceScreen(key) &&
        <Link href={workspaceUrl(`/${key}`, buildingId)}
            aria-current={page === key ? 'page' : undefined}
            aria-label={key === 'notifications' && unreadCount > 0 ? `Notifications, ${unreadCount} unread` : undefined}
            key={key}>{label}{key === 'notifications' && unreadCount > 0 &&
              <span className="badge" aria-hidden="true">{unreadCount > 99 ? '99+' : unreadCount}</span>}</Link>)}</nav>
      <p className="muted">Simulated payments only</p>
    </aside>
    <div className="workspace-content"><header className="topbar">
      <label>Building<select value={buildingId} disabled={!!leaseId} onChange={event => setSelection({ buildings: buildings.data, id: event.target.value })} aria-label="Selected building">
        {leaseId && !lease.data && <option value="">{lease.error ? 'Lease building unavailable' : 'Loading lease building...'}</option>}
        {!buildings.data && <option value="" disabled>{buildings.loading ? 'Loading buildings...' : 'Buildings unavailable'}</option>}
        {buildings.data && (profile.data && permits(profile.data, 'Administrator') ? <option value="">All buildings</option> :
          buildings.data.length === 0 && <option value="" disabled>No buildings assigned</option>)}
        {buildings.data?.map(b => <option value={b.id} key={b.id}>{b.name}</option>)}
      </select></label>
      <div><span>{auth.name}</span><button onClick={() => auth.signOut().then(onSignedOut).catch(setError)}>Sign out</button></div>
    </header><main id="main-content" tabIndex={-1}>
      {profileDenied ? <RouteStatus status={403} /> : <ErrorMessage error={error || profile.error || buildings.error || notificationCount.error} />}
      {!!profile.error && !profileDenied && <p>Your identity may not have an enabled application account. An administrator must provision it and assign roles.
        <button onClick={refresh}>Retry</button></p>}
      {!!buildings.error && !profile.error && <button onClick={refresh}>Retry loading buildings</button>}
      {((profile.loading && !profile.data) || (buildings.loading && !buildings.data)) &&
        <p role="status">Loading your workspace...</p>}
      {profile.data && buildings.data && <Application.Provider value={{
        api, profile: profile.data, buildings: buildings.data, buildingId, revision, unreadCount, refresh, download: saveFile,
      }}>{leaseId ? (lease.loading ? <p role="status">Loading lease...</p> :
        lease.data ? <section className="card">
          <h1>Lease for unit {lease.data.unitNumber}</h1>
          <p>Building: {buildings.data.find(b => b.id === lease.data?.buildingId)?.name}</p>
          <dl><dt>Start date</dt><dd>{lease.data.from}</dd><dt>End date (exclusive)</dt><dd>{lease.data.until}</dd></dl>
          <LeaseDocument key={lease.data.id} leaseId={lease.data.id} />
          <Link href={workspaceUrl('/residents', lease.data.buildingId)}>View all leases in this building</Link>
        </section> : lease.error instanceof ApiError && (lease.error.status === 403 || lease.error.status === 404) ?
          <RouteStatus status={lease.error.status} /> :
          <section><ErrorMessage error={lease.error} /><button onClick={refresh}>Retry loading lease</button></section>) :
        !isWorkspaceScreen(page) ? <RouteStatus status={404} /> : allowed ?
        <Route key={buildingId} route={route} dedicatedRepair={!!workOrderId} unitId={unitId} /> : <RouteStatus status={403} />}</Application.Provider>}
    </main></div>
  </div>;
}

function Route({ route, dedicatedRepair, unitId }: { route: string; dedicatedRepair: boolean; unitId?: string }) {
  const [page, id] = route.split('/');
  switch (page) {
    case 'dashboard': return <DashboardPage />;
    case 'properties': return <PropertiesPage />;
    case 'map': return <BuildingMapPage unitId={unitId} />;
    case 'residents': return <ResidentsPage />;
    case 'work-orders': return id ? <WorkOrderPage key={id} id={id} dedicatedRoute={dedicatedRepair} /> : <MaintenancePage />;
    case 'billing': return <BillingPage />;
    case 'announcements': return <AnnouncementsPage />;
    case 'notifications': return <NotificationsPage />;
    case 'administration': return <AdministrationPage />;
    case 'audit': return <AuditPage />;
    case 'settings': return <SettingsPage />;
    default: return <RouteStatus status={404} />;
  }
}
export default App;
