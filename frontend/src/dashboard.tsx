import React, { useEffect, useState } from 'react';
import Link from 'next/link';
import { all, permits, useApplication } from './context';
import { Role, WorkOrder } from './types';
import { date, ErrorMessage, useLoad } from './ui';
import { AnnouncementWidget, AuditWidget, Facts, managerModules, MapWidget,
  NotificationsWidget, platformModules, residentModules, Widget } from './dashboard-widgets';
import { useTechnicianModules } from './technician-dashboard';
import { workOrdersHref } from './work-order-navigation';
import { workStatusLabel } from './maintenance';
import { DashboardLayout } from './dashboard-layout';
import { read, type ReadPath } from './workspace-api';
import { openSessionChangeChannel } from './auth';

const dashboards: { role: Role; title: string; description: string }[] = [
  { role: 'Administrator', title: 'Platform dashboard', description: 'Access, buildings, configuration, and measured worker health.' },
  { role: 'BuildingManager', title: 'Building manager dashboard', description: 'Current building operations, maintenance, leases, and finances.' },
  { role: 'Technician', title: 'My queue', description: 'Your assigned work, deadlines, and locations.' },
  { role: 'Resident', title: 'Resident home', description: 'Your home, requests, statements, readings, and building news.' },
];

export function DashboardPage() {
  const { profile, buildingId } = useApplication();
  return <DashboardContent key={`${profile.id}-${buildingId}`} />;
}

function useSummary<P extends ReadPath>(enabled: boolean, path: P) {
  const { api, profile, buildingId, revision } = useApplication();
  return useLoad(() => enabled ? read(api, path) : Promise.resolve(null), [api, profile, buildingId, revision, enabled, path]);
}

function summaryModules<T>(result: { data?: T | null; error?: unknown; loading: boolean },
  title: string, modules: (data: T) => React.ReactNode) {
  return result.data ? modules(result.data) : <Widget title={title}>
    <ErrorMessage error={result.error} />
    {result.loading && <p role="status">Loading dashboard data...</p>}
    {!!result.error && <p>Use Refresh dashboard to try again. Other available modules remain usable.</p>}
  </Widget>;
}

function DashboardContent() {
  const { buildingId, buildings, profile, refresh } = useApplication();
  const roles = dashboards.filter(d => d.role === 'Administrator'
    ? permits(profile, d.role) : !!buildingId && permits(profile, d.role, buildingId));
  const has = (role: Role) => roles.some(d => d.role === role);
  const administrator = has('Administrator'), manager = has('BuildingManager'), resident = has('Resident');
  const platformData = useSummary(administrator, '/dashboard/administrator');
  const managerData = useSummary(manager, `/dashboard/manager?buildingId=${buildingId}`);
  const residentData = useSummary(resident, `/dashboard/resident?buildingId=${buildingId}`);
  const technicianModules = useTechnicianModules(has('Technician'));
  return <>
    <div className="section-heading dashboard-heading"><h1>{roles.length === 1 ? roles[0].title : 'Your dashboard'}</h1>
      <button onClick={refresh}>Refresh dashboard</button></div>
    <p className="muted">{buildings.find(b => b.id === buildingId)?.name || 'All authorized buildings'}.
      {' '}Only your assigned roles and accessible records are shown. Multiple roles remain additive.</p>
    {roles.length === 0 && <p>No dashboard role applies to this building. Select an assigned building or contact an administrator.</p>}
    <section aria-label="Dashboard modules"><DashboardLayout>
      {administrator && summaryModules(platformData, 'Platform summary', data => platformModules(data, buildingId))}
      {manager && summaryModules(managerData, 'Building operations summary', data => managerModules(data, buildingId))}
      {manager && <WorkQueue key="Open work orders" role="BuildingManager" />}
      {manager && <MapWidget key="2D floor map" />}
      {technicianModules}
      {resident && summaryModules(residentData, 'Home & statement summary', data => residentModules(data, buildingId, !manager))}
      {resident && <WorkQueue key="My open requests" role="Resident" />}
      {(manager || resident) && <AnnouncementWidget key="Latest announcements" />}
      {(administrator || manager) && <AuditWidget key="Recent audit activity" platform={administrator} />}
      <NotificationsWidget key="My notifications" />
      <Widget title="My profile & access">
        {permits(profile, 'Resident') && <PersonalContact />}
        <p>Your current role assignments are managed by an administrator.</p>
        <ul>{profile.roles.map(grant => <li key={grant.id}>
          {grant.role === 'BuildingManager' ? 'Building manager' : grant.role}
          {' · '}{grant.role === 'Administrator' ? 'Platform-wide' :
            buildings.find(b => b.id === grant.buildingId)?.name || 'Assigned building'}
        </li>)}</ul>
      </Widget>
    </DashboardLayout></section>
  </>;
}

function PersonalContact() {
  const { api, profile, revision } = useApplication();
  const accountId = profile.id;
  const [sessionView, setSessionView] = useState(() => ({
    visible: !document.hidden && (typeof BroadcastChannel !== 'undefined' || document.hasFocus()), generation: 0,
  }));
  useEffect(() => {
    const channel = openSessionChangeChannel();
    const invalidate = () => setSessionView(current => ({
      visible: !document.hidden && (channel !== undefined || document.hasFocus()), generation: current.generation + 1,
    }));
    const hide = () => setSessionView(current => ({ ...current, visible: false }));
    channel?.addEventListener('message', invalidate);
    document.addEventListener('visibilitychange', invalidate);
    window.addEventListener('focus', invalidate);
    if (!channel) window.addEventListener('blur', hide);
    return () => {
      channel?.close();
      document.removeEventListener('visibilitychange', invalidate);
      window.removeEventListener('focus', invalidate);
      window.removeEventListener('blur', hide);
    };
  }, []);
  const { data, error, loading } = useLoad(async () => {
    if (!sessionView.visible) return;
    async function verifyAccount() {
      if ((await read(api, '/me')).id !== accountId)
        throw new Error('Your signed-in account changed. Refresh the dashboard to continue.');
    }
    await verifyAccount();
    // Both account checks could see A while the shared cookie is briefly B.
    const contact = await read(api, `/me/profile?expectedAccountId=${encodeURIComponent(accountId)}`);
    await verifyAccount();
    return contact;
  }, [api, accountId, revision, sessionView]);
  if (!sessionView.visible) return null;
  return <>
    {loading && <p role="status">Loading your contact details...</p>}
    <ErrorMessage error={error} />
    {!!error && <p>Use Refresh dashboard to try again.</p>}
    {data && <div className="profile-contact"><Facts values={[
      ['Name', data.displayName], ['Email', data.email], ['Phone', data.phone],
    ]} /></div>}
  </>;
}

function WorkQueue({ role }: { role: Role }) {
  const { api, buildingId, profile, revision } = useApplication();
  const work = useLoad(() => all(api, `/work-orders?buildingId=${buildingId}&sort=due`),
    [api, buildingId, revision, profile]);
  const now = new Date();
  const pending = work.data?.filter(w => w.buildingId === buildingId && !['Closed', 'Cancelled'].includes(w.status) &&
    (role !== 'Resident' || w.reportedBy === profile.id)) || [];
  const overdue = (w: WorkOrder) => w.status !== 'Resolved' && new Date(w.dueAt) < now;
  const dueToday = (w: WorkOrder) => w.status !== 'Resolved' && new Date(w.dueAt).toDateString() === now.toDateString();
  return <>
    <Widget title={role === 'Resident' ? 'My open requests' : 'Open work orders'}>
      <ErrorMessage error={work.error} />
      {work.loading && <p role="status">Loading work orders...</p>}
      {work.data && <>
        <Facts values={[[ 'Open', pending.length ], ['Due today', pending.filter(dueToday).length],
          ['Overdue', pending.filter(overdue).length]]} />
        {pending.length === 0 ? <p className="empty">No matching open work orders.</p> :
          <ul className="dashboard-requests">{pending.slice(0, 5).map(w => <li key={w.id}>
            <Link href={workOrdersHref(buildingId, w.id)}>{w.title}</Link>
            <p>{workStatusLabel(w.status)} · {w.priority}</p>
            <p>Due {date(w.dueAt)}{overdue(w) && ' · Overdue'}</p>
          </li>)}</ul>}
        {pending.length > 5 && <p>Showing the first 5 of {pending.length} open work orders.</p>}
      </>}
      <Link href={workOrdersHref(buildingId)}>{role === 'Resident' ? 'Submit a request or open a timeline' : 'Open work-order details, status, notes & photos'}</Link>
    </Widget>
  </>;
}
