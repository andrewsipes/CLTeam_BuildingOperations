import React from 'react';
import Link from 'next/link';
import { useApplication } from './context';
import { Announcement, Audit, BuildingMap, Dashboard, Notification, Page, WorkStatus } from './types';
import { ManagerDashboard, MeteringSnapshot, PlatformDashboard, ResidentDashboard } from './dashboard-types';
import { amount, date, ErrorMessage, useLoad } from './ui';
import { FloorMap } from './pages';
import { workspaceUrl } from './workspace-navigation';
import { workStatusLabel } from './maintenance';

export function Widget({ title, children, className = '' }: { title: string; children: React.ReactNode; className?: string }) {
  return <section className={`card dashboard-card ${className}`} aria-label={title}><h3>{title}</h3>{children}</section>;
}
export function Facts({ values }: { values: [string, React.ReactNode][] }) {
  return <dl>{values.map(([label, value]) => <React.Fragment key={label}><dt>{label}</dt><dd>{value}</dd></React.Fragment>)}</dl>;
}
export function DashboardData<T>({ path, children, title }: {
  path: string; children: (data: T) => React.ReactNode; title?: string;
}) {
  const { api, revision, buildingId, profile } = useApplication();
  const result = useLoad(() => api<T>(path), [api, path, buildingId, profile, revision]);
  const status = <><ErrorMessage error={result.error} />
    {result.loading && <p role="status">Loading dashboard data...</p>}
    {!!result.error && <p>Use Refresh dashboard to try again. Other available modules remain usable.</p>}</>;
  return <>{!result.data && (title ? <Widget title={title}>{status}</Widget> : status)}
    {result.data && children(result.data)}</>;
}

function MeteringWidget({ data }: { data: MeteringSnapshot }) {
  const { buildingId } = useApplication();
  return <Widget title="Meters & readings">
    <Facts values={[[ 'Active meters', data.activeMeters ], ['Without a reading this month', data.missingReadings]]} />
    <p className="muted">Calendar month starting {data.periodStart} (UTC). Not a billing-readiness check.</p>
    {data.meters.length === 0 && <p>No active meters available.</p>}
    {data.meters.map(m => <p key={m.id}><strong>{m.serialNumber}</strong> · {m.utility}<br />
      {m.value === null ? 'No reading recorded' : `${m.value} · ${m.readingDate}`}</p>)}
    {data.activeMeters > data.meters.length && <p>Showing {data.meters.length} of {data.activeMeters} meters.</p>}
    <Link href={workspaceUrl('/billing', buildingId)}>View meters and record readings</Link>
  </Widget>;
}

export function residentModules(data: ResidentDashboard, buildingId: string, includeMetering = true) {
  return <>
    <Widget title="My unit">
      {data.units.length === 0 && <p>No current lease. Contact your building manager.</p>}
      {data.units.map(u => <article key={u.id}><strong>Unit {u.number}</strong><p>{u.floor} · Area: {u.area}</p></article>)}
      <Link href={workspaceUrl('/residents', buildingId)}>My unit & household</Link>
    </Widget>
    <Widget title="Latest statement & balance">
      <Facts values={[[ 'Outstanding balance', amount(data.outstandingBalance) ]]} />
      {data.latestStatement ? <>
        <p>Unit {data.latestStatement.unit} · {data.latestStatement.from} to {data.latestStatement.until} (end exclusive)</p>
        <Facts values={[[ 'Issued', date(data.latestStatement.issuedAt) ], ['Statement total', amount(data.latestStatement.total) ], ['Paid', amount(data.latestStatement.paid)],
          ['Statement balance', amount(data.latestStatement.balance)], ['Due date', data.latestStatement.dueDate]]} />
      </> : <p>No statements issued to your household.</p>}
      <Link href={workspaceUrl('/billing', buildingId)}>Statements & simulated payments</Link>
    </Widget>
    {includeMetering && <MeteringWidget key="Meters & readings" data={data.metering} />}
  </>;
}

export function managerModules(data: ManagerDashboard, buildingId: string) {
  return <>
    <Widget title="Building & occupancy">
      <strong>{data.property.name}</strong>
      <Facts values={[[ 'Residential occupancy', data.property.residentialUnits === 0 ? 'Not applicable (no residential units)' :
        `${(100 * data.property.leasedUnits / data.property.residentialUnits).toLocaleString(undefined, { maximumFractionDigits: 1 })}%` ],
        ['Residential units', data.property.residentialUnits], ['Units with current leases', data.property.leasedUnits],
        ['Vacant units', data.property.residentialUnits - data.property.leasedUnits], ['Floors', data.property.floors], ['Shared spaces', data.property.sharedSpaces],
        ['People', data.property.people], ['Current owners', data.property.currentOwners]]} />
      <p className="muted">Current leases in this building; shared spaces are excluded. Select another assigned building to compare occupancy.</p>
      <Link href={workspaceUrl('/properties', buildingId)}>Buildings, floors & units</Link>{' · '}
      <Link href={workspaceUrl('/residents', buildingId)}>Persons, ownership & leases</Link>
    </Widget>
    <Widget title="Maintenance overview">
      <Facts values={[[ 'Open work orders', data.workload.open ], ['Awaiting assignment', data.workload.unassigned],
        ['Unresolved SLA breaches', data.workload.slaBreaches]]} />
      <p className="muted">Open includes resolved requests awaiting closure. SLA breaches count unresolved requests only.</p>
      <h4>By status</h4><Facts values={(['Submitted', 'Triaged', 'Assigned', 'InProgress', 'OnHold', 'Resolved'] as WorkStatus[])
        .map(s => [workStatusLabel(s), data.workload.byStatus.find(value => value.label === s)?.count ?? 0])} />
      <Link href={workspaceUrl('/work-orders', buildingId)}>Triage & assign work orders</Link>
    </Widget>
    <Widget title="Work priorities & ageing">
      <h4>By priority</h4><Facts values={['Urgent', 'High', 'Normal', 'Low']
        .map(p => [p, data.workload.byPriority.find(value => value.label === p)?.count ?? 0])} />
      <h4>Age of open requests</h4><Facts values={[[ 'Up to 7 days', data.workload.upToSevenDays ],
        ['Over 7 to 30 days', data.workload.eightToThirtyDays], ['Over 30 days', data.workload.overThirtyDays]]} />
      <Link href={workspaceUrl('/work-orders', buildingId)}>Review work orders</Link>
    </Widget>
    <Widget title="Leases expiring">
      <Facts values={[[ 'Within 30 days', data.leases.within30Days ], ['Within 60 days', data.leases.within60Days],
        ['Within 90 days', data.leases.within90Days]]} />
      <p className="muted">Cumulative windows for current leases; end dates are exclusive.</p>
      {data.leases.upcoming.length === 0 && <p>No current leases expire in the next 90 days.</p>}
      {data.leases.upcoming.map(l => <p key={l.id}>Unit {l.unit} · {l.household} · Ends {l.until}</p>)}
      <Link href={workspaceUrl('/residents', buildingId)}>Manage leases</Link>
    </Widget>
    <Widget title="Billing runs & balances">
      <Facts values={[[ 'Outstanding balance', amount(data.finance.outstandingBalance) ], ['Issued statements', data.finance.statements]]} />
      <h4>Recent issued billing runs</h4>
      {data.finance.recentRuns.length === 0 && <p>No billing runs issued.</p>}
      {data.finance.recentRuns.map(r => <p key={r.id}>{r.from} to {r.until} (end exclusive)<br />
        Due {r.dueDate} · Common expenses: {amount(r.sharedCost)}</p>)}
      <Link href={workspaceUrl('/billing', buildingId)}>Preview billing, issue statements & review payments</Link>
    </Widget>
    <MeteringWidget key="Meters & readings" data={data.metering} />
    <Widget title="Current tariffs">
      {data.tariffs.length === 0 && <p>No effective tariffs configured.</p>}
      {data.tariffs.map(t => <p key={t.utility}><strong>{t.utility}</strong> · {amount(t.rate)} per unit · Effective {t.effectiveFrom}</p>)}
      <Link href={workspaceUrl('/billing', buildingId)}>Manage tariffs & common expenses</Link>
    </Widget>
  </>;
}

export function platformModules(data: PlatformDashboard, buildingId: string) {
  return <>
    <Widget title="Users & roles">
      <Facts values={[[ 'User accounts', data.accounts ], ['Enabled accounts', data.enabledAccounts],
        ['Disabled accounts', data.disabledAccounts], ['Enabled without roles', data.accountsWithoutRoles]]} />
      <h4>Enabled users by role</h4><Facts values={data.usersByRole.map(r => [r.label === 'BuildingManager' ? 'Building manager' : r.label, r.count])} />
      <p className="muted">Platform-wide, distinct users per role. One person can have multiple roles.</p>
      <Link href={workspaceUrl('/administration', buildingId)}>Users, roles & building assignments</Link>
    </Widget>
    <Widget title="Buildings overview">
      <p>{data.buildingCount} buildings platform-wide</p>
      {data.buildings.length === 0 && <p>No buildings configured.</p>}
      {data.buildings.map(b => <article key={b.id}><strong>{b.name}</strong>
        <p>{b.floors} floors · {b.units} units · {b.openWorkOrders} open work orders</p></article>)}
      {data.buildingCount > data.buildings.length && <p>Showing the first {data.buildings.length} buildings by name.</p>}
      <Link href={workspaceUrl('/properties', buildingId)}>Manage buildings</Link>
    </Widget>
    <Widget title="Configuration">
      <Facts values={[[ 'Enabled categories', data.configuration.categories ], ['Enabled utility types', data.configuration.utilityTypes]]} />
      <h4>SLA policies</h4>{data.configuration.sla.length === 0 && <p>No SLA policies configured.</p>}
      {data.configuration.sla.map(s => <p key={s.priority}>{s.priority}: {s.hours}h deadline ·
        {' '}{s.autoCloseHours}h configured auto-close (minimum seven-day resident reopen window applies)</p>)}
      <Link href={workspaceUrl('/settings', buildingId)}>SLA policies, categories & utility types</Link>
    </Widget>
    <Widget title="Background-job health">
      <strong className={`badge job-health job-health-${data.jobs.status.toLowerCase()}`}>{data.jobs.status}</strong>
      <Facts values={[[ 'Last started', data.jobs.lastStartedAt ? date(data.jobs.lastStartedAt) : 'Not observed' ],
        ['Last completed', data.jobs.lastCompletedAt ? date(data.jobs.lastCompletedAt) : 'Not observed'],
        ['Last failure', data.jobs.lastFailedAt ? date(data.jobs.lastFailedAt) : 'None observed'],
        ['Consecutive failures', data.jobs.consecutiveFailures], ['Pending notifications', data.pendingNotifications]]} />
      <p className="muted">This API instance since restart. Stale means no new run started within 90 seconds; not durable or cluster-wide history.</p>
    </Widget>
  </>;
}

export function AnnouncementWidget() {
  const { buildingId } = useApplication();
  return <Widget title="Latest announcements"><DashboardData<Page<Announcement>>
    path={`/announcements?buildingId=${buildingId}&page=1&pageSize=3`}>{data => <>
      {data.items.length === 0 && <p>No announcements available.</p>}
      {data.items.map(n => <article key={n.id}><h4>{n.title}</h4><p className="preserve dashboard-announcement">{n.body}</p>
        <small>{n.expired ? 'Expired' : n.published ? 'Published' : 'Scheduled'} · {date(n.publishAt)}</small></article>)}
      <Link href={workspaceUrl('/announcements', buildingId)}>All announcements</Link>
    </>}</DashboardData></Widget>;
}

export function AuditWidget({ platform = false }: { platform?: boolean }) {
  const { buildingId, download } = useApplication();
  const [error, setError] = React.useState<unknown>();
  return <Widget title="Recent audit activity"><ErrorMessage error={error} />
    <DashboardData<Page<Audit>> path={`/audit?page=1&pageSize=5${!platform && buildingId ? `&buildingId=${buildingId}` : ''}`}>{data => <>
      {data.items.length === 0 && <p>No recent audit activity.</p>}
      {data.items.map(a => <article key={a.id}><strong>{a.action.replaceAll('.', ' ').replaceAll('_', ' ')}</strong>
        <p>{a.actorName || (a.actorId ? 'Unknown user' : 'Scheduler')} · {date(a.at)}</p></article>)}
      <Link href={workspaceUrl('/audit', buildingId)}>View audit trail</Link>
      {buildingId && <button onClick={() => download(`/buildings/${buildingId}/work-orders.csv`, 'work-orders.csv').catch(setError)}>Export work orders CSV</button>}
    </>}</DashboardData>
  </Widget>;
}

export function MapWidget() {
  const { api, buildingId, revision, profile } = useApplication();
  const map = useLoad(() => api<BuildingMap>(`/buildings/${buildingId}/map`), [api, buildingId, profile, revision]);
  return <Widget title="2D floor map"><ErrorMessage error={map.error} />
    {map.loading && <p role="status">Loading floor map...</p>}
    {map.data && <FloorMap map={map.data} embedded />}
    <Link href={workspaceUrl('/map', buildingId)}>Open floor map</Link>
  </Widget>;
}

export function NotificationsWidget() {
  const { buildingId } = useApplication();
  return <Widget title="My notifications">
    <DashboardData<Dashboard> path="/dashboard">{data =>
      <Facts values={[[ 'Unread notifications', data.unreadNotifications ]]} />}</DashboardData>
    <DashboardData<Page<Notification>> path="/notifications?page=1&pageSize=3">{data => <>
      {data.items.length === 0 && <p>No notifications yet.</p>}
      {data.items.map(n => <p key={n.id}>{n.kind.replaceAll('.', ' ')} · {n.read ? 'Read' : 'Unread'} · {date(n.at)}</p>)}
    </>}</DashboardData>
    <Link href={workspaceUrl('/notifications', buildingId)}>View my notifications</Link>
  </Widget>;
}
