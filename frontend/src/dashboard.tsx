import React, { useState } from 'react';
import { all, permits, useApplication } from './context';
import { Role, WorkOrder } from './types';
import { date, ErrorMessage, useLoad } from './ui';
import { AnnouncementWidget, AuditWidget, Facts, ManagerOverview, MapWidget,
  NotificationsWidget, PlatformOverview, ResidentOverview, Widget } from './dashboard-widgets';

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
        {d.role === 'Technician' && <WorkQueue role={d.role} />}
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
  const [filter, setFilter] = useState('all');
  const work = useLoad(() => all<WorkOrder>(api, `/work-orders?buildingId=${buildingId}&sort=due`),
    [api, buildingId, revision, profile]);
  const now = new Date();
  const pending = work.data?.filter(w => w.buildingId === buildingId && !['Closed', 'Cancelled'].includes(w.status) &&
    (role !== 'Technician' || w.technicianId === profile.id && w.status !== 'Resolved') &&
    (role !== 'Resident' || w.reportedBy === profile.id)) || [];
  const overdue = (w: WorkOrder) => w.status !== 'Resolved' && new Date(w.dueAt) < now;
  const dueToday = (w: WorkOrder) => w.status !== 'Resolved' && new Date(w.dueAt).toDateString() === now.toDateString();
  const visible = pending.filter(w => filter === 'all' || (filter === 'today' ? dueToday(w) : overdue(w)));
  return <>
    <Widget title={role === 'Resident' ? 'My open requests' : role === 'Technician' ? 'Assigned work' : 'Open work orders'}>
      <ErrorMessage error={work.error} />
      {work.loading && <p role="status">Loading work orders...</p>}
      {work.data && <>
        <Facts values={[[ 'Open', pending.length ], ['Due today', pending.filter(dueToday).length],
          ['Overdue', pending.filter(overdue).length]]} />
        {role === 'Technician' && <div className="filters">
          <label>Queue filter<select value={filter} onChange={e => setFilter(e.target.value)}>
            <option value="all">All assigned ({pending.length})</option>
            <option value="today">Due today ({pending.filter(dueToday).length})</option>
            <option value="overdue">Overdue ({pending.filter(overdue).length})</option>
          </select></label><small>Deadlines use your local time.</small>
        </div>}
        {visible.length === 0 ? <p className="empty">No matching open work orders.</p> :
          <div className="table-scroll"><table><thead><tr><th>Request</th><th>Status</th><th>Priority</th><th>Due</th></tr></thead>
            <tbody>{visible.slice(0, 5).map(w => <tr key={w.id}>
              <td><a href={`#work-orders/${w.id}`}>{w.title}</a></td><td>{w.status}</td><td>{w.priority}</td>
              <td>{date(w.dueAt)}{overdue(w) && ' · Overdue'}</td>
            </tr>)}</tbody></table></div>}
        {visible.length > 5 && <p>Showing the first 5 of {visible.length} open work orders.</p>}
      </>}
      <a href="#work-orders">{role === 'Resident' ? 'Submit a request or open a timeline' : 'Open work-order details, status, notes & photos'}</a>
    </Widget>
    {role === 'Technician' && work.data && <MapWidget assigned={pending} />}
  </>;
}
