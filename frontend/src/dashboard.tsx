import React from 'react';
import Link from 'next/link';
import { all, permits, useApplication } from './context';
import { Role, WorkOrder } from './types';
import { date, ErrorMessage, useLoad } from './ui';
import { AnnouncementWidget, AuditWidget, Facts, ManagerOverview, MapWidget,
  NotificationsWidget, PlatformOverview, ResidentOverview, Widget } from './dashboard-widgets';
import { TechnicianDashboard } from './technician-dashboard';
import { workOrdersHref } from './work-order-navigation';

const dashboards: { role: Role; title: string; description: string }[] = [
  { role: 'Administrator', title: 'Platform dashboard', description: 'Access, buildings, configuration, and measured worker health.' },
  { role: 'BuildingManager', title: 'Building manager dashboard', description: 'Current building operations, maintenance, leases, and finances.' },
  { role: 'Technician', title: 'My queue', description: 'Your assigned work, deadlines, and locations.' },
  { role: 'Resident', title: 'Resident home', description: 'Your home, requests, statements, readings, and building news.' },
];

export function DashboardPage() {
  const { buildingId, buildings, profile, refresh } = useApplication();
  const roles = dashboards.filter(d => d.role === 'Administrator'
    ? permits(profile, d.role) : !!buildingId && permits(profile, d.role, buildingId));
  return <>
    <div className="section-heading"><h1>{roles.length === 1 ? roles[0].title : 'Your dashboards'}</h1>
      <button onClick={refresh}>Refresh dashboard</button></div>
    <p className="muted">{buildings.find(b => b.id === buildingId)?.name || 'All authorized buildings'}.
      {' '}Only your assigned roles and accessible records are shown. Multiple roles remain additive.</p>
    {roles.length === 0 && <p>No dashboard role applies to this building. Select an assigned building or contact an administrator.</p>}
    {roles.map(d => <section key={d.role} className="dashboard-role" aria-label={d.title}>
      <h2>{d.title}</h2><p>{d.description}</p>
      <div className="dashboard-grid">
        {d.role === 'Administrator' && <><PlatformOverview /><AuditWidget /></>}
        {d.role === 'BuildingManager' && <><ManagerOverview /><WorkQueue role={d.role} />
          <MapWidget /><AnnouncementWidget /><AuditWidget /></>}
        {d.role === 'Technician' && <TechnicianDashboard key={`${profile.id}-${buildingId}`} />}
        {d.role === 'Resident' && <><ResidentOverview /><WorkQueue role={d.role} /><AnnouncementWidget /></>}
      </div>
    </section>)}
    <div className="dashboard-grid">
      <NotificationsWidget />
      <Widget title="My profile & access">
        <p>Your current role assignments are managed by an administrator.</p>
        <ul>{profile.roles.map(grant => <li key={grant.id}>
          {grant.role === 'BuildingManager' ? 'Building manager' : grant.role}
          {' · '}{grant.role === 'Administrator' ? 'Platform-wide' :
            buildings.find(b => b.id === grant.buildingId)?.name || 'Assigned building'}
        </li>)}</ul>
      </Widget>
    </div>
  </>;
}

function WorkQueue({ role }: { role: Role }) {
  const { api, buildingId, profile, revision } = useApplication();
  const work = useLoad(() => all<WorkOrder>(api, `/work-orders?buildingId=${buildingId}&sort=due`),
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
          <div className="table-scroll"><table><thead><tr><th>Request</th><th>Status</th><th>Priority</th><th>Due</th></tr></thead>
            <tbody>{pending.slice(0, 5).map(w => <tr key={w.id}>
              <td><Link href={workOrdersHref(buildingId, w.id)}>{w.title}</Link></td><td>{w.status}</td><td>{w.priority}</td>
              <td>{date(w.dueAt)}{overdue(w) && ' · Overdue'}</td>
            </tr>)}</tbody></table></div>}
        {pending.length > 5 && <p>Showing the first 5 of {pending.length} open work orders.</p>}
      </>}
      <Link href={workOrdersHref(buildingId)}>{role === 'Resident' ? 'Submit a request or open a timeline' : 'Open work-order details, status, notes & photos'}</Link>
    </Widget>
  </>;
}
