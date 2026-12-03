import React, { useState } from 'react';
import { all, permits, useApplication } from './context';
import { Account, Announcement, Audit, BuildingMap, Dashboard, Lease, Notification, Occupancy, Person, RoleGrant, Sla } from './types';
import { ActionForm, amount, Collection, date, ErrorMessage, Field, number, optional, text, today, useLoad } from './ui';

export function DashboardPage() {
  const { api, buildingId, revision } = useApplication();
  const { data, error, loading } = useLoad(() => api<Dashboard>(`/dashboard${buildingId ? `?buildingId=${buildingId}` : ''}`), [api, buildingId, revision]);
  return <><h1>Your overview</h1><p className="muted">Current information for the buildings and records you can access.</p>
    <ErrorMessage error={error} />{loading && <p role="status">Loading overview...</p>}
    {data && <div className="metrics">
      {[[data.openWorkOrders, 'Open repairs'], [data.overdueWorkOrders, 'Overdue repairs'],
        [amount(data.outstandingBalance), 'Outstanding balance'], [data.unreadNotifications, 'Unread notifications']]
        .map(([value, label]) => <section className="card metric" key={label}><strong>{value}</strong><span>{label}</span></section>)}
    </div>}
    <section className="card"><h2>Get things done</h2><div className="quick-links">
      <a href="#work-orders">Report or manage a repair</a><a href="#billing">View statements</a><a href="#announcements">Read building announcements</a>
    </div></section>
  </>;
}

export function useMap() {
  const { api, buildingId, revision } = useApplication();
  return useLoad(() => buildingId ? api<BuildingMap>(`/buildings/${buildingId}/map`) : Promise.resolve(null), [api, buildingId, revision]);
}
export function UnitOptions({ includeShared = true }: { includeShared?: boolean }) {
  const map = useMap();
  if (map.error) return <option value="">Unit lookup failed. Refresh the page.</option>;
  if (map.loading) return <option value="">Loading units...</option>;
  return <><option value="">Select a unit</option>{map.data?.units.filter(u => includeShared || !u.isCommonSpace)
    .map(u => <option value={u.id} key={u.id}>{u.number}{u.isCommonSpace ? ' (shared)' : ''}</option>)}</>;
}

export function PropertiesPage() {
  const { api, buildingId, buildings, profile, refresh } = useApplication();
  const map = useMap();
  const manager = permits(profile, 'BuildingManager', buildingId);
  const selected = buildings.find(b => b.id === buildingId);
  return <><h1>Properties</h1>{selected && <p>{selected.name} · {selected.address}</p>}<ErrorMessage error={map.error} />
    {map.data && <section className="card"><h2>Building map</h2>
      <p className="muted">Orange = open repair; green = occupied; gray = no visible status. Use the selector below to view lease history.</p>
      {map.data.floors.map(floor => {
        const units = map.data!.units.filter(u => u.floorId === floor.id);
        const width = Math.max(400, ...units.map(u => u.x + u.width + 10));
        const height = Math.max(100, ...units.map(u => u.y + u.height + 10));
        return <div key={floor.id}><h3>{floor.name}</h3><svg className="floor-map" viewBox={`0 0 ${width} ${height}`} role="img" aria-label={`${floor.name} unit layout`}>
          {units.map(unit => <g key={unit.id}>
            <rect x={unit.x} y={unit.y} width={unit.width} height={unit.height} rx="4"
              fill={map.data!.openWorkOrderUnitIds.includes(unit.id) ? '#f5be72' : map.data!.occupiedUnitIds?.includes(unit.id) ? '#a7d8c4' : '#e1e6eb'} />
            <text x={unit.x + unit.width / 2} y={unit.y + unit.height / 2} textAnchor="middle" dominantBaseline="middle">{unit.number}</text>
          </g>)}
        </svg></div>;
      })}
      <div className="table-scroll"><table><thead><tr><th>Unit</th><th>Area</th><th>Type</th><th>Identifier</th></tr></thead>
        <tbody>{map.data.units.map(u => <tr key={u.id}><td>{u.number}</td><td>{u.area}</td><td>{u.isCommonSpace ? 'Shared space' : 'Residential'}</td><td><code>{u.id}</code></td></tr>)}</tbody></table></div>
    </section>}
    <LeaseHistory />
    <div className="form-grid">
      {permits(profile, 'Administrator') && <ActionForm title="Create building" onSuccess={refresh} onSubmit={f =>
        api('/buildings', 'POST', { name: text(f, 'name'), address: text(f, 'address') })}>
        <Field label="Building name"><input name="name" required maxLength={120} /></Field>
        <Field label="Address"><input name="address" required maxLength={300} /></Field>
      </ActionForm>}
      {manager && buildingId && <>
        <ActionForm key={`edit-${buildingId}`} title="Edit building" onSuccess={refresh} onSubmit={f =>
          api(`/buildings/${buildingId}`, 'PUT', { name: text(f, 'name'), address: text(f, 'address') })}>
          <Field label="Name"><input name="name" defaultValue={selected?.name} required maxLength={120} /></Field>
          <Field label="Address"><input name="address" defaultValue={selected?.address} required maxLength={300} /></Field>
        </ActionForm>
        <ActionForm title="Add floor" onSuccess={refresh} onSubmit={f =>
          api(`/buildings/${buildingId}/floors`, 'POST', { name: text(f, 'name'), number: number(f, 'number') })}>
          <Field label="Floor name"><input name="name" required maxLength={100} /></Field>
          <Field label="Floor number"><input name="number" type="number" required /></Field>
        </ActionForm>
        <ActionForm title="Add unit or shared space" onSuccess={refresh} onSubmit={f =>
          api(`/buildings/${buildingId}/units`, 'POST', {
            floorId: text(f, 'floorId'), number: text(f, 'number'), area: number(f, 'area'),
            x: number(f, 'x'), y: number(f, 'y'), width: number(f, 'width'), height: number(f, 'height'),
            isCommonSpace: f.get('shared') === 'on',
          })}>
          <Field label="Floor"><select name="floorId" required><option value="">Select a floor</option>
            {map.data?.floors.map(f => <option value={f.id} key={f.id}>{f.name}</option>)}</select></Field>
          <Field label="Unit number"><input name="number" required maxLength={30} /></Field>
          <Field label="Area"><input name="area" type="number" min="0.0001" step="0.0001" max="1000000" required /></Field>
          <div className="inline-fields">{['x', 'y', 'width', 'height'].map((key, index) =>
            <Field label={`Map ${key}`} key={key}><input name={key} type="number" min={index < 2 ? 0 : '0.0001'} step="0.0001" max="1000000" defaultValue={index < 2 ? 0 : 90} required /></Field>)}</div>
          <Field label="Shared space"><input name="shared" type="checkbox" /></Field>
        </ActionForm>
      </>}
    </div></>;
}

function LeaseHistory() {
  const { api, revision, buildingId, profile } = useApplication();
  const [unit, setUnit] = useState('');
  const map = useMap();
  const safeUnit = map.data?.units.some(u => u.id === unit) ? unit : '';
  return <section className="card"><h2>Lease and occupancy history</h2>
    <Field label="View leases for unit"><select value={safeUnit} onChange={e => setUnit(e.target.value)}><UnitOptions includeShared={false} /></select></Field>
    {safeUnit && <Collection<Lease> api={api} revision={revision} path={`/units/${safeUnit}/leases`} columns={['Lease ID', 'Household ID', 'From', 'Until (exclusive)', 'Monthly rent', 'State']}>
      {l => <><td><code>{l.id}</code></td><td><code>{l.householdId}</code></td><td>{l.from}</td><td>{l.until}</td><td>{amount(l.monthlyRent)}</td><td>{l.cancelled ? 'Cancelled' : 'Recorded'}</td></>}
    </Collection>}
    {safeUnit && permits(profile, 'BuildingManager', buildingId) && <Collection<Occupancy> api={api} revision={revision}
      path={`/units/${safeUnit}/occupancy`} columns={['Lease ID', 'Occupied from', 'Until (exclusive)']}>
      {o => <><td><code>{o.leaseId}</code></td><td>{o.from}</td><td>{o.until || 'Open-ended'}</td></>}
    </Collection>}
  </section>;
}

export function ResidentsPage() {
  const { api, profile, buildingId, revision, refresh } = useApplication();
  const [created, setCreated] = useState<{ personId: string; householdId: string; leaseId: string }>();
  const [existingHousehold, setExistingHousehold] = useState('');
  if (!buildingId || !permits(profile, 'BuildingManager', buildingId)) return <p>Select a building you manage to view residents.</p>;
  return <><h1>Residents & leases</h1>
    <Collection<Person> api={api} revision={revision} path={`/buildings/${buildingId}/residents`} columns={['Resident', 'Person ID']}>
      {p => <><td>{p.displayName}</td><td><code>{p.id}</code></td></>}
    </Collection>
    {created && <section className="notice success" role="status">Move-in recorded. Use the person ID in People & access to connect an Entra account.
      <p>Person: <code>{created.personId}</code></p><p>Household: <code>{created.householdId}</code></p><p>Lease: <code>{created.leaseId}</code></p></section>}
    <div className="form-grid">
      <ActionForm title="Move in a new resident" onSuccess={value => {
        setCreated(value as { personId: string; householdId: string; leaseId: string });
        refresh();
      }} onSubmit={async f => {
        const value = await api(`/buildings/${buildingId}/residents`, 'POST', {
          unitId: text(f, 'unitId'), displayName: text(f, 'displayName'), householdName: text(f, 'householdName'),
          from: text(f, 'from'), until: text(f, 'until'), monthlyRent: number(f, 'rent'),
        });
        return value;
      }}>
        <Field label="Resident name"><input name="displayName" required maxLength={120} /></Field>
        <Field label="Household name"><input name="householdName" required maxLength={120} /></Field>
        <LeaseFields />
      </ActionForm>
      <ActionForm title="Lease to an existing household" onSuccess={refresh} onSubmit={f =>
        api(`/units/${text(f, 'unitId')}/leases`, 'POST', { householdId: text(f, 'householdId'), from: text(f, 'from'), until: text(f, 'until'), monthlyRent: number(f, 'rent') })}>
        <Field label="Household ID (from lease history)"><input name="householdId" required value={existingHousehold} onChange={e => setExistingHousehold(e.target.value)} /></Field>
        <LeaseFields />
      </ActionForm>
      <ActionForm title="Record unit ownership" onSuccess={refresh} onSubmit={f => api(`/units/${text(f, 'unitId')}/owners`, 'POST', {
        personId: text(f, 'personId'), from: text(f, 'from'), until: optional(f, 'until'),
      })}>
        <Field label="Unit"><select name="unitId" required><UnitOptions /></select></Field>
        <Field label="Owner person ID"><input name="personId" required /></Field>
        <Field label="From"><input type="date" name="from" required defaultValue={today()} /></Field>
        <Field label="Until (optional, exclusive)"><input type="date" name="until" /></Field>
      </ActionForm>
      <ActionForm title="Record occupancy history" onSuccess={refresh} onSubmit={f => api(`/leases/${text(f, 'lease')}/occupancy`, 'POST', {
        from: text(f, 'from'), until: optional(f, 'until'),
      })}>
        <Field label="Lease ID (from Properties history)"><input name="lease" required /></Field>
        <Field label="Occupied from"><input name="from" type="date" defaultValue={today()} required /></Field>
        <Field label="Occupied until (optional, exclusive)"><input name="until" type="date" /></Field>
      </ActionForm>
    </div>
    {created && <button onClick={() => setExistingHousehold(created.householdId)}>Use new household for another lease</button>}
  </>;
}
function LeaseFields() {
  return <><Field label="Residential unit"><select name="unitId" required><UnitOptions includeShared={false} /></select></Field>
    <Field label="Lease start"><input name="from" type="date" defaultValue={today()} required /></Field>
    <Field label="Lease end (exclusive)"><input name="until" type="date" required /></Field>
    <Field label="Monthly rent"><input name="rent" type="number" min="0" max="100000000" step="0.01" required /></Field></>;
}

export function AnnouncementsPage() {
  const { api, buildingId, profile, revision, refresh } = useApplication();
  const map = useMap();
  return <><h1>Announcements</h1>
    <Collection<Announcement> api={api} revision={revision} path={`/announcements${buildingId ? `?buildingId=${buildingId}` : ''}`}>
      {a => <article className="card"><h2>{a.title}</h2><p className="preserve">{a.body}</p>
        <small>{date(a.publishAt)} to {date(a.expiresAt)} · {a.expired ? 'Expired' : a.published ? 'Published' : 'Scheduled'}</small></article>}
    </Collection>
    {buildingId && permits(profile, 'BuildingManager', buildingId) && <ActionForm title="Schedule announcement" onSuccess={refresh}
      onSubmit={f => api('/announcements', 'POST', {
        buildingId, floorId: optional(f, 'floor'), targetRole: optional(f, 'role'), title: text(f, 'title'), body: text(f, 'body'),
        publishAt: new Date(text(f, 'publish')).toISOString(), expiresAt: new Date(text(f, 'expires')).toISOString(),
      })}>
      <Field label="Title"><input name="title" required maxLength={160} /></Field>
      <Field label="Message"><textarea name="body" required maxLength={4000} /></Field>
      <Field label="Floor audience"><select name="floor"><option value="">Entire building</option>
        {map.data?.floors.map(f => <option key={f.id} value={f.id}>{f.name}</option>)}</select></Field>
      <Field label="Role audience"><select name="role"><option value="">All roles</option>
        {['Resident', 'Technician', 'BuildingManager'].map(r => <option key={r}>{r}</option>)}</select></Field>
      <Field label="Publish at (your local time)"><input name="publish" type="datetime-local" required /></Field>
      <Field label="Expires at (your local time)"><input name="expires" type="datetime-local" required /></Field>
      <p className="muted">The scheduler publishes and expires announcements within its next 30-second tick.</p>
    </ActionForm>}</>;
}

export function NotificationsPage() {
  const { api, revision, unreadCount, refresh } = useApplication();
  const [error, setError] = useState<unknown>();
  const [updating, setUpdating] = useState(false);
  async function setRead(id: string, read: boolean) {
    setUpdating(true); setError(undefined);
    try { await api(`/notifications/${id}/${read ? 'read' : 'unread'}`, 'POST'); refresh(); }
    catch (reason) { setError(reason); }
    finally { setUpdating(false); }
  }
  async function markAllRead() {
    setUpdating(true); setError(undefined);
    try { await api('/notifications/read-all', 'POST'); refresh(); }
    catch (reason) { setError(reason); }
    finally { setUpdating(false); }
  }
  return <><h1>Notifications</h1><button onClick={refresh}>Refresh inbox</button>
    <button disabled={updating || unreadCount === 0} onClick={markAllRead}>Mark all as read</button>
    <ErrorMessage error={error} />
    <Collection<Notification> api={api} revision={revision} path="/notifications">
      {n => <article className={`card ${n.read ? '' : 'unread'}`}><h2>{n.kind.replaceAll('.', ' ')}</h2><p>{date(n.at)}</p>
        {n.kind.startsWith('work_order.') && <a href={`/#work-orders/${n.resourceId}`}>Open repair</a>}
        {/* eslint-disable-next-line @next/next/no-html-link-for-pages -- Native navigation replaces the legacy workspace hash. */}
        {n.kind.startsWith('statement.') && <a href="/#billing">View statements</a>}
        {/* eslint-disable-next-line @next/next/no-html-link-for-pages -- Native navigation replaces the legacy workspace hash. */}
        {n.kind === 'lease.expiring' && <a href="/#residents">View leases</a>}
        {/* eslint-disable-next-line @next/next/no-html-link-for-pages -- Native navigation replaces the legacy workspace hash. */}
        {n.kind === 'announcement.published' && <a href="/#announcements">View announcement</a>}
        {/* eslint-disable-next-line @next/next/no-html-link-for-pages -- Native navigation replaces the legacy workspace hash. */}
        {n.kind === 'meter.reading_recorded' && <a href="/#billing">Review meter readings</a>}
        <p><small>Record: {n.resourceId}</small></p>
        <button disabled={updating} onClick={() => setRead(n.id, !n.read)}>
          Mark as {n.read ? 'unread' : 'read'}
        </button></article>}
    </Collection></>;
}

export function AdministrationPage() {
  const { api, profile, buildings, revision, refresh } = useApplication();
  const [person, setPerson] = useState<Person>();
  const [household, setHousehold] = useState('');
  const [account, setAccount] = useState('');
  const [role, setRole] = useState('Resident');
  const [failure, setFailure] = useState<unknown>();
  const people = useLoad(() => permits(profile, 'Administrator') ? all<Person>(api, '/people') : Promise.resolve([]), [api, profile, revision]);
  const grants = useLoad(() => account ? api<RoleGrant[]>(`/accounts/${account}/roles`) : Promise.resolve([]), [api, account, revision]);
  if (!permits(profile, 'Administrator')) return <p>Administrator access is required.</p>;
  return <><h1>People & access</h1><p>An Entra user needs an application account and a role. No passwords are stored here.</p>
    <ErrorMessage error={people.error || grants.error || failure} />
    <Collection<Account> api={api} revision={revision} path="/accounts" columns={['Person', 'Account ID', 'Entra object ID', 'State', 'Access']}>
      {a => <><td>{people.data?.find(p => p.id === a.personId)?.displayName || a.personId}</td><td><code>{a.id}</code></td>
        <td><code>{a.objectId}</code></td><td>{a.enabled ? 'Enabled' : 'Disabled'}</td>
        <td><button onClick={() => setAccount(a.id)}>Manage roles</button></td></>}
    </Collection>
    {person && <div className="notice success">Created person: {person.displayName} · <code>{person.id}</code>
      <button onClick={refresh}>Refresh person choices</button></div>}
    <div className="form-grid">
      <ActionForm title="Create person" onSubmit={f => api('/people', 'POST', { displayName: text(f, 'name') })}
        onSuccess={value => { setPerson(value as Person); refresh(); }}>
        <Field label="Display name"><input name="name" required maxLength={120} /></Field>
      </ActionForm>
      <ActionForm title="Connect Entra account" onSuccess={refresh} onSubmit={f =>
        api('/accounts', 'POST', { personId: text(f, 'person'), objectId: text(f, 'object') })}>
        <Field label="Person"><select name="person" required><option value="">Choose a person</option>
          {people.data?.map(p => <option key={p.id} value={p.id}>{p.displayName}</option>)}</select></Field>
        <Field label="Entra user object ID (not the app client ID)"><input name="object" required /></Field>
      </ActionForm>
      <ActionForm title="Grant application role" onSuccess={refresh} onSubmit={f => api(`/accounts/${text(f, 'account')}/roles`, 'POST', {
        role, buildingId: role === 'Administrator' ? null : text(f, 'building'),
      })}>
        <Field label="Account ID"><input name="account" value={account} onChange={e => setAccount(e.target.value)} required /></Field>
        <Field label="Role"><select value={role} onChange={e => setRole(e.target.value)}>
          {['Resident', 'Technician', 'BuildingManager', 'Administrator'].map(r => <option key={r}>{r}</option>)}</select></Field>
        {role !== 'Administrator' && <Field label="Building"><select name="building" required><option value="">Choose building</option>
          {buildings.map(b => <option key={b.id} value={b.id}>{b.name}</option>)}</select></Field>}
      </ActionForm>
      <ActionForm title="Create household" onSubmit={f => api<{ id: string }>('/households', 'POST', { name: text(f, 'name') })}
        onSuccess={value => setHousehold((value as { id: string }).id)}>
        <Field label="Household name"><input name="name" required maxLength={120} /></Field>
      </ActionForm>
      <ActionForm title="Add household member" onSuccess={refresh} onSubmit={f => api(`/households/${text(f, 'household')}/members`, 'POST', {
        personId: text(f, 'person'), from: text(f, 'from'), until: optional(f, 'until'),
      })}>
        <Field label="Household ID"><input name="household" required value={household} onChange={e => setHousehold(e.target.value)} /></Field>
        <Field label="Household member"><select name="person" required><option value="">Choose a person</option>
          {people.data?.map(p => <option key={p.id} value={p.id}>{p.displayName}</option>)}</select></Field>
        <Field label="Member from"><input name="from" type="date" required defaultValue={today()} /></Field>
        <Field label="Member until (optional, exclusive)"><input name="until" type="date" /></Field>
      </ActionForm>
    </div>
    {account && <section className="card"><h2>Assigned roles</h2>{grants.data?.map(grant => <p key={grant.id}>
      {grant.role} · {buildings.find(b => b.id === grant.buildingId)?.name || 'Global'}
      <button disabled={account === profile.id && grant.role === 'Administrator'} onClick={async () => {
        if (!window.confirm(`Revoke ${grant.role} for this account?`)) return;
        try { await api(`/accounts/${account}/roles/${grant.id}`, 'DELETE'); refresh(); }
        catch (reason) { setFailure(reason); }
      }}>Revoke</button></p>)}</section>}
  </>;
}

export function AuditPage() {
  const { api, profile, buildingId, revision, download } = useApplication();
  const [error, setError] = useState<unknown>();
  if (!buildingId || !permits(profile, 'BuildingManager', buildingId)) return <p>Select a building you manage.</p>;
  return <><h1>Audit & export</h1><ErrorMessage error={error} />
    <button onClick={() => download(`/buildings/${buildingId}/work-orders.csv`, 'work-orders.csv').catch(setError)}>Download work-order CSV</button>
    <Collection<Audit> api={api} path={`/audit?buildingId=${buildingId}`} revision={revision} columns={['When', 'Action', 'Resource', 'Actor', 'Reference']}>
      {a => <><td>{date(a.at)}</td><td>{a.action}</td><td><code>{a.resourceId}</code></td><td>{a.actorId || 'Scheduler'}</td><td>{a.correlationId}</td></>}
    </Collection></>;
}

export function SettingsPage() {
  const { api, profile, revision, refresh } = useApplication();
  const policies = useLoad(() => permits(profile, 'Administrator') ? api<Sla[]>('/settings/sla') : Promise.resolve([]), [api, profile, revision]);
  if (!permits(profile, 'Administrator')) return <p>Administrator access is required.</p>;
  return <><h1>Service-level settings</h1><p>Elapsed-hour deadlines apply to new work. Changing a policy does not silently rewrite existing deadlines.</p>
    <ErrorMessage error={policies.error} /><div className="form-grid">{policies.data?.map(s => <ActionForm key={s.priority}
      title={`${s.priority} priority`} onSuccess={refresh} onSubmit={f => api(`/settings/sla/${s.priority}`, 'PUT', {
        hours: number(f, 'hours'), autoCloseHours: number(f, 'auto'),
      })}>
      <Field label="Resolution deadline (hours)"><input name="hours" type="number" min="1" max="8760" required defaultValue={s.hours} /></Field>
      <Field label="Auto-close after resolution (hours)"><input name="auto" type="number" min="1" max="8760" required defaultValue={s.autoCloseHours} /></Field>
    </ActionForm>)}</div></>;
}
