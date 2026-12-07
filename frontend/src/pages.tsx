import React, { useEffect, useRef, useState } from 'react';
import { all, permits, readsBuilding, useApplication } from './context';
import { workOrdersHref } from './work-order-navigation';
import { Account, Announcement, Audit, BuildingLease, BuildingMap, CatalogEntry, Dashboard, Household, HouseholdMember, Lease, Notification, Occupancy, Ownership, Person, Role, RoleGrant, Sla } from './types';
import { ActionForm, amount, Collection, date, ErrorMessage, Field, number, optional, text, today, useLoad, VersionedRemoval } from './ui';

export function DashboardPage() {
  const { api, buildingId, revision, profile } = useApplication();
  const { data, error, loading } = useLoad(() => api<Dashboard>(`/dashboard${buildingId ? `?buildingId=${buildingId}` : ''}`), [api, buildingId, revision]);
  return <><h1>Your overview</h1><p className="muted">Current information for the buildings and records you can access.</p>
    <ErrorMessage error={error} />{loading && <p role="status">Loading overview...</p>}
    {data && <div className="metrics">
      {[[data.openWorkOrders, 'Open repairs'], [data.overdueWorkOrders, 'Overdue repairs'],
        [amount(data.outstandingBalance), 'Outstanding balance'], [data.unreadNotifications, 'Unread notifications']]
        .map(([value, label]) => <section className="card metric" key={label}><strong>{value}</strong><span>{label}</span></section>)}
    </div>}
    <section className="card"><h2>Get things done</h2><div className="quick-links">
      <a href="#work-orders">View maintenance queue</a>
      {(readsBuilding(profile, buildingId) || permits(profile, 'Resident', buildingId)) && <a href="#billing">View statements</a>}
      <a href="#announcements">Read building announcements</a>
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
  const { profile, buildingId } = useApplication();
  return readsBuilding(profile, buildingId) ? <PropertyManagementPage /> :
    <p role="alert">Your role does not have access to property management.</p>;
}

export function BuildingMapPage() {
  const { buildingId } = useApplication();
  const map = useMap();
  return <><h1>Floor map</h1><ErrorMessage error={map.error} />
    {!buildingId && <p>Select a building to view its map.</p>}
    {map.loading && <p role="status">Loading floor map...</p>}
    {map.data && <FloorMap map={map.data} />}
  </>;
}

function FloorMap({ map, inventory = false }: { map: BuildingMap; inventory?: boolean }) {
  return <section className="card"><h2>Building map</h2>
    <p className="muted">Orange = open repair; green = occupied; gray = no visible status.</p>
    {map.floors.map(floor => {
      const units = map.units.filter(u => u.floorId === floor.id);
      const width = Math.max(400, ...units.map(u => u.x + u.width + 10));
      const height = Math.max(100, ...units.map(u => u.y + u.height + 10));
      return <div key={floor.id}><h3>{floor.name}</h3><svg className="floor-map" viewBox={`0 0 ${width} ${height}`} role="img" aria-label={`${floor.name} unit layout`}>
        {units.map(unit => <g key={unit.id}>
          <rect x={unit.x} y={unit.y} width={unit.width} height={unit.height} rx="4"
            fill={map.openWorkOrderUnitIds.includes(unit.id) ? '#f5be72' : map.occupiedUnitIds?.includes(unit.id) ? '#a7d8c4' : '#e1e6eb'} />
          <text x={unit.x + unit.width / 2} y={unit.y + unit.height / 2} textAnchor="middle" dominantBaseline="middle">{unit.number}</text>
        </g>)}
      </svg></div>;
    })}
    {inventory && <div className="table-scroll"><table><thead><tr><th>Unit</th><th>Area</th><th>Type</th></tr></thead>
      <tbody>{map.units.map(u => <tr key={u.id}><td>{u.number}</td><td>{u.area}</td><td>{u.isCommonSpace ? 'Shared space' : 'Residential'}</td></tr>)}</tbody></table></div>}
  </section>;
}

function PropertyManagementPage() {
  const { api, buildingId, buildings, profile, refresh } = useApplication();
  const map = useMap();
  const manager = readsBuilding(profile, buildingId);
  const selected = buildings.find(b => b.id === buildingId);
  return <><h1>Properties</h1>{selected && <p>{selected.name} · {selected.address}</p>}<ErrorMessage error={map.error} />
    {map.data && <FloorMap map={map.data} inventory />}
    {manager && <LeaseHistory />}
    <div className="form-grid">
      {permits(profile, 'Administrator') && <ActionForm title="Create building" onSuccess={refresh} onSubmit={f =>
        api('/buildings', 'POST', { name: text(f, 'name'), address: text(f, 'address') })}>
        <Field label="Building name"><input name="name" required maxLength={120} /></Field>
        <Field label="Address"><input name="address" required maxLength={300} /></Field>
      </ActionForm>}
      {permits(profile, 'Administrator') && selected && <VersionedRemoval api={api} path={`/buildings/${selected.id}`}
        version={selected.version} title={`Delete unused building ${selected.name}`} onSuccess={refresh}
        explanation="Only unused buildings can be deleted. Remove empty floors and role assignments first. Operational and financial history cannot be deleted here." />}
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
        <LayoutEditor />
      </>}
    </div></>;
}

function LayoutEditor() {
  const { api, buildingId, refresh } = useApplication();
  const map = useMap();
  const [unitId, setUnitId] = useState('');
  const [floorId, setFloorId] = useState('');
  const unit = map.data?.units.find(u => u.id === unitId);
  const floor = map.data?.floors.find(f => f.id === floorId);
  return <section className="card"><h2>Edit floors and unit layouts</h2>
    <Field label="Floor to edit"><select value={floorId} onChange={e => setFloorId(e.target.value)}>
      <option value="">Choose floor</option>{map.data?.floors.map(f => <option key={f.id} value={f.id}>{f.name}</option>)}
    </select></Field>
    {floor && <ActionForm key={floor.id} title="Edit floor" onSuccess={refresh} onSubmit={f =>
      api(`/buildings/${buildingId}/floors/${floor.id}`, 'PUT', { name: text(f, 'name'), number: number(f, 'number') })}>
      <Field label="Updated floor name"><input name="name" defaultValue={floor.name} required maxLength={100} /></Field>
      <Field label="Updated floor number"><input name="number" type="number" defaultValue={floor.number} required /></Field>
    </ActionForm>}
    {floor && <VersionedRemoval key={`delete-${floor.id}`} api={api} path={`/buildings/${buildingId}/floors/${floor.id}`}
      version={floor.version} title={`Delete empty floor ${floor.name}`} onSuccess={refresh}
      explanation="The floor must have no units or announcement history." />}
    <Field label="Unit to edit"><select value={unitId} onChange={e => setUnitId(e.target.value)}><UnitOptions /></select></Field>
    {unit && <ActionForm key={unit.id} title="Edit unit and layout" onSuccess={refresh} onSubmit={f =>
      api(`/buildings/${buildingId}/units/${unit.id}`, 'PUT', {
        floorId: text(f, 'floor'), number: text(f, 'number'), area: number(f, 'area'), x: number(f, 'x'), y: number(f, 'y'),
        width: number(f, 'width'), height: number(f, 'height'), isCommonSpace: f.get('shared') === 'on',
      })}>
      <Field label="Updated unit floor"><select name="floor" defaultValue={unit.floorId} required>
        {map.data?.floors.map(f => <option key={f.id} value={f.id}>{f.name}</option>)}</select></Field>
      <Field label="Updated unit number"><input name="number" defaultValue={unit.number} required maxLength={30} /></Field>
      <Field label="Updated unit area"><input name="area" type="number" defaultValue={unit.area} min="0.0001" step="0.0001" max="1000000" required /></Field>
      {(['x', 'y', 'width', 'height'] as const).map((key, index) =>
        <Field label={`Updated map ${key}`} key={key}><input name={key} type="number" defaultValue={unit[key]}
          min={index < 2 ? 0 : '0.0001'} step="0.0001" max="1000000" required /></Field>)}
      <Field label="Updated shared space"><input name="shared" type="checkbox" defaultChecked={unit.isCommonSpace} /></Field>
    </ActionForm>}
    {unit && <VersionedRemoval key={`delete-${unit.id}`} api={api} path={`/buildings/${buildingId}/units/${unit.id}`}
      version={unit.version} title={`Delete unused unit ${unit.number}`} onSuccess={refresh}
      explanation="Only units without lease, ownership, meter, repair, or billing history can be deleted." />}
  </section>;
}

function LeaseHistory() {
  const { api, revision, buildingId, profile } = useApplication();
  const [unit, setUnit] = useState('');
  const map = useMap();
  const safeUnit = map.data?.units.some(u => u.id === unit) ? unit : '';
  return <section className="card"><h2>Lease and occupancy history</h2>
    <Field label="View leases for unit"><select value={safeUnit} onChange={e => setUnit(e.target.value)}><UnitOptions includeShared={false} /></select></Field>
    {safeUnit && <Collection<Lease> api={api} revision={revision} path={`/units/${safeUnit}/leases`} columns={['Household', 'From', 'Until (exclusive)', 'Monthly rent', 'State']}>
      {l => <><td>{l.householdName}</td><td>{l.from}</td><td>{l.until}</td><td>{amount(l.monthlyRent)}</td>
        <td>{l.cancelled ? 'Cancelled' : 'Recorded'}
          {permits(profile, 'BuildingManager', buildingId) && <details><summary>Change lease</summary><LeaseEditor lease={l} /></details>}</td></>}
    </Collection>}
    {safeUnit && <Collection<Ownership> api={api} revision={revision}
      path={`/units/${safeUnit}/owners`} columns={['Owner', 'From', 'Until (exclusive)']}>
      {o => <><td>{o.personName}</td><td>{o.from}</td><td>{o.until || 'Open-ended'}
        {permits(profile, 'BuildingManager', buildingId) && <details><summary>Change ownership dates</summary>
          <PeriodEditor title={`Ownership for ${o.personName}`} path={`/units/${safeUnit}/owners/${o.id}`} period={o} />
        </details>}</td></>}
    </Collection>}
    {safeUnit && readsBuilding(profile, buildingId) && <Collection<Occupancy> api={api} revision={revision}
      path={`/units/${safeUnit}/occupancy`} columns={['Household', 'Occupied from', 'Until (exclusive)']}>
      {o => <><td>{o.householdName}</td><td>{o.from}</td><td>{o.until || 'Open-ended'}
        {permits(profile, 'BuildingManager', buildingId) && <details><summary>Change occupancy dates</summary>
          <PeriodEditor title={`Occupancy for ${o.householdName}`} path={`/leases/${o.leaseId}/occupancy/${o.id}`} period={o} />
        </details>}</td></>}
    </Collection>}
  </section>;
}

function LeaseEditor({ lease }: { lease: Lease }) {
  const { api, refresh } = useApplication();
  return <ActionForm title={`Edit lease for ${lease.householdName}`} onSuccess={refresh} onSubmit={f =>
    api(`/leases/${lease.id}`, 'PUT', {
      from: text(f, 'from'), until: text(f, 'until'), monthlyRent: number(f, 'rent'), cancelled: f.get('cancelled') === 'on', version: lease.version,
    })}>
    <Field label="Updated lease start"><input name="from" type="date" defaultValue={lease.from} required /></Field>
    <Field label="Updated lease end (exclusive)"><input name="until" type="date" defaultValue={lease.until} required /></Field>
    <Field label="Updated monthly rent"><input name="rent" type="number" defaultValue={lease.monthlyRent} min="0" max="100000000" step="0.01" required /></Field>
    <Field label="Cancel lease"><input name="cancelled" type="checkbox" defaultChecked={lease.cancelled} /></Field>
    <p>To end a tenancy, set its end date. Issued rent and periods cannot be changed or cancelled; records are retained.</p>
  </ActionForm>;
}

function PeriodEditor({ title, path, period }: { title: string; path: string; period: { from: string; until: string | null; version: string } }) {
  const { api, refresh } = useApplication();
  return <ActionForm title={title} onSuccess={refresh} onSubmit={f =>
    api(path, 'PUT', { from: text(f, 'from'), until: optional(f, 'until'), version: period.version })}>
    <Field label="Updated from"><input name="from" type="date" defaultValue={period.from} required /></Field>
    <Field label="Updated until (optional, exclusive)"><input name="until" type="date" defaultValue={period.until || ''} /></Field>
  </ActionForm>;
}

export function ResidentsPage() {
  const { api, profile, buildingId, revision, refresh } = useApplication();
  const [created, setCreated] = useState<{ personId: string; householdId: string; leaseId: string }>();
  const [existingHousehold, setExistingHousehold] = useState('');
  const [createdHousehold, setCreatedHousehold] = useState<Household>();
  const [householdBuilding, setHouseholdBuilding] = useState(buildingId);
  if (householdBuilding !== buildingId) {
    setHouseholdBuilding(buildingId);
    setCreated(undefined); setCreatedHousehold(undefined); setExistingHousehold('');
  }
  const manager = permits(profile, 'BuildingManager', buildingId);
  const people = useLoad(() => buildingId && manager ? all<Person>(api, `/buildings/${buildingId}/people`) : Promise.resolve([]),
    [api, buildingId, manager, revision]);
  const residents = useLoad(() => buildingId && manager ? all<Person>(api, `/buildings/${buildingId}/residents`) : Promise.resolve([]),
    [api, buildingId, manager, revision]);
  const households = useLoad(() => buildingId && manager ? all<Household>(api, `/buildings/${buildingId}/households`) : Promise.resolve([]),
    [api, buildingId, manager, revision]);
  const leases = useLoad(() => buildingId && manager ? all<Lease>(api, `/buildings/${buildingId}/leases`) : Promise.resolve([]),
    [api, buildingId, manager, revision]);
  const householdChoices = [...(households.data || []), ...(createdHousehold && !households.data?.some(h => h.id === createdHousehold.id) ? [createdHousehold] : [])];
  const personOptions = <><option value="">Choose a person</option>{people.data?.map(p => <option key={p.id} value={p.id}>{p.displayName}</option>)}</>;
  const householdOptions = <><option value="">Choose a household</option>{householdChoices.map(h => <option key={h.id} value={h.id}>{h.name}</option>)}</>;
  if (!buildingId || !(readsBuilding(profile, buildingId) || permits(profile, 'Resident', buildingId)))
    return <p>Select an authorized building to view resident records.</p>;
  return <><h1>Residents & leases</h1><ErrorMessage error={people.error || residents.error || households.error || leases.error} />
    {readsBuilding(profile, buildingId) && <section className="card" aria-labelledby="existing-leases-title">
      <h2 id="existing-leases-title">Existing leases</h2>
      <p>View recorded leases with the residents linked to each household during the lease period. End dates are exclusive.</p>
      <Collection<BuildingLease> api={api} revision={revision} path={`/buildings/${buildingId}/leases`}
        columns={['Residents', 'Household', 'Unit', 'From', 'Until (exclusive)', 'Monthly rent', 'Date status']}>
        {l => <><td>{l.residentNames.length ? l.residentNames.join(', ') : 'No household members recorded for this lease'}</td>
          <td>{l.householdName}</td><td>{l.unitNumber}</td><td>{l.from}</td><td>{l.until}</td><td>{amount(l.monthlyRent)}</td>
          <td>{l.cancelled ? 'Cancelled' : l.from > today() ? 'Upcoming' : l.until <= today() ? 'Ended' : 'Current'}
            {manager && <details><summary>Change lease</summary><LeaseEditor lease={l} /></details>}</td></>}
      </Collection>
    </section>}
    <Collection<Person> api={api} revision={revision} path={`/buildings/${buildingId}/people`} columns={['Person']}>
      {p => <td>{p.displayName}</td>}
    </Collection>
    <Collection<Person> api={api} revision={revision} path={`/buildings/${buildingId}/residents`} columns={['Resident']}>
      {p => <td>{p.displayName}</td>}
    </Collection>
    {!readsBuilding(profile, buildingId) && permits(profile, 'Resident', buildingId) && <LeaseHistory />}
    {created && <section className="notice success" role="status">Move-in recorded. Use Invite resident access below to create a login.</section>}
    {manager && <div className="form-grid">
      <ActionForm title="Create building person" onSuccess={refresh} onSubmit={f =>
        api(`/buildings/${buildingId}/people`, 'POST', { displayName: text(f, 'name') })}>
        <Field label="New person's display name"><input name="name" required maxLength={120} /></Field>
      </ActionForm>
      {profile.localAccountsEnabled && <ActionForm title="Invite resident with local login" submit="Create resident login" onSuccess={refresh}
        onSubmit={f => api(`/buildings/${buildingId}/resident-invitations/local`, 'POST', {
          personId: text(f, 'person'), userName: text(f, 'username'), password: text(f, 'password'),
        })}>
        <p>Development only. Creates a new resident account for this building; no email is sent. Existing accounts must use their current login.</p>
        <Field label="Resident for local login"><select name="person" required defaultValue={created?.personId || ''}>
          <option value="">Choose a resident</option>{residents.data?.map(p => <option key={p.id} value={p.id}>{p.displayName}</option>)}</select></Field>
        <LocalLoginFields />
      </ActionForm>}
      <details><summary>Invite resident access (advanced Microsoft sign-in setup)</summary>
      <ActionForm key={created?.personId || 'existing'} title="Invite resident access" onSuccess={refresh} onSubmit={f =>
        api(`/buildings/${buildingId}/resident-invitations`, 'POST', { personId: text(f, 'person'), objectId: text(f, 'object') })}>
        <p>Provision Resident access for an existing resident of this building. No email is sent. The resident signs in with their Entra account.</p>
        <Field label="Resident to invite"><select name="person" required defaultValue={created?.personId || ''}>
          <option value="">Choose a resident</option>{residents.data?.map(p => <option key={p.id} value={p.id}>{p.displayName}</option>)}</select></Field>
        <Field label="Resident Entra object ID"><input name="object" required /></Field>
      </ActionForm></details>
      <ActionForm title="Update resident name" onSuccess={refresh} onSubmit={f =>
        api(`/buildings/${buildingId}/people/${text(f, 'person')}`, 'PUT', { displayName: text(f, 'name') })}>
        <Field label="Person to update"><select name="person" required>{personOptions}</select></Field>
        <Field label="Updated display name"><input name="name" required maxLength={120} /></Field>
      </ActionForm>
      {householdChoices.some(h => h.id === existingHousehold) && <section className="card"><h3>Household membership dates</h3>
        <ActionForm title="Rename selected household" onSuccess={refresh} onSubmit={f =>
          api(`/households/${existingHousehold}`, 'PUT', {
            name: text(f, 'name'), version: householdChoices.find(h => h.id === existingHousehold)!.version,
          })}>
          <Field label="Updated household name"><input name="name" required maxLength={120}
            key={existingHousehold} defaultValue={householdChoices.find(h => h.id === existingHousehold)?.name} /></Field>
        </ActionForm>
        <Collection<HouseholdMember> api={api} revision={revision} path={`/households/${existingHousehold}/members`}>
          {m => <details><summary>{m.personName}: {m.from} to {m.until || 'Open-ended'}</summary>
            <PeriodEditor title={`Membership for ${m.personName}`} path={`/households/${existingHousehold}/members/${m.id}`} period={m} />
          </details>}
        </Collection>
      </section>}
      <ActionForm title="Create building household" onSubmit={f =>
        api<{ id: string }>('/households', 'POST', { buildingId, name: text(f, 'name') })}
        onSuccess={value => { const household = value as Household; setCreatedHousehold(household); setExistingHousehold(household.id); refresh(); }}>
        <Field label="New household name"><input name="name" required maxLength={120} /></Field>
      </ActionForm>
      <ActionForm title="Add household member" onSuccess={refresh} onSubmit={f =>
        api(`/households/${text(f, 'household')}/members`, 'POST', {
          personId: text(f, 'person'), from: text(f, 'from'), until: optional(f, 'until'),
        })}>
        <Field label="Household for member"><select name="household" required value={existingHousehold} onChange={e => setExistingHousehold(e.target.value)}>{householdOptions}</select></Field>
        <Field label="Household member"><select name="person" required>{personOptions}</select></Field>
        <Field label="Member from"><input name="from" type="date" defaultValue={today()} required /></Field>
        <Field label="Member until"><input name="until" type="date" /></Field>
      </ActionForm>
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
        <Field label="Household to lease to"><select name="householdId" required value={existingHousehold} onChange={e => setExistingHousehold(e.target.value)}>{householdOptions}</select></Field>
        <LeaseFields />
      </ActionForm>
      <ActionForm title="Record unit ownership" onSuccess={refresh} onSubmit={f => api(`/units/${text(f, 'unitId')}/owners`, 'POST', {
        personId: text(f, 'personId'), from: text(f, 'from'), until: optional(f, 'until'),
      })}>
        <Field label="Unit"><select name="unitId" required><UnitOptions /></select></Field>
        <Field label="Owner"><select name="personId" required>{personOptions}</select></Field>
        <Field label="From"><input type="date" name="from" required defaultValue={today()} /></Field>
        <Field label="Until (optional, exclusive)"><input type="date" name="until" /></Field>
      </ActionForm>
      <ActionForm title="Record occupancy history" onSuccess={refresh} onSubmit={f => api(`/leases/${text(f, 'lease')}/occupancy`, 'POST', {
        from: text(f, 'from'), until: optional(f, 'until'),
      })}>
        <Field label="Lease"><select name="lease" required><option value="">Choose a lease</option>
          {leases.data?.filter(l => !l.cancelled).map(l => <option key={l.id} value={l.id}>
            Unit {l.unitNumber} · {l.householdName} · {l.from} to {l.until}</option>)}</select></Field>
        <Field label="Occupied from"><input name="from" type="date" defaultValue={today()} required /></Field>
        <Field label="Occupied until (optional, exclusive)"><input name="until" type="date" /></Field>
      </ActionForm>
    </div>}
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
        <small>{date(a.publishAt)} to {date(a.expiresAt)} · {a.expired ? 'Expired / withdrawn' : a.published ? 'Published' : 'Scheduled'}</small>
        {!a.expired && readsBuilding(profile, a.buildingId) && <details><summary>Edit or withdraw announcement</summary><AnnouncementEditor announcement={a} /></details>}
      </article>}
    </Collection>
    {buildingId && readsBuilding(profile, buildingId) && <ActionForm title="Schedule announcement" onSuccess={refresh}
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

function AnnouncementEditor({ announcement: a }: { announcement: Announcement }) {
  const { api, refresh } = useApplication();
  const map = useLoad(() => api<BuildingMap>(`/buildings/${a.buildingId}/map`), [api, a.buildingId]);
  const localTime = (value: string) => {
    const instant = new Date(value);
    return new Date(instant.getTime() - instant.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
  };
  return <><ErrorMessage error={map.error} /><ActionForm title={`Edit announcement ${a.title}`} onSuccess={refresh} onSubmit={f =>
    api(`/announcements/${a.id}`, 'PUT', {
      title: text(f, 'title'), body: text(f, 'body'), version: a.version,
      floorId: a.published ? a.floorId : optional(f, 'floor'), targetRole: a.published ? a.targetRole : optional(f, 'role'),
      publishAt: a.published ? a.publishAt : new Date(text(f, 'publish')).toISOString(),
      expiresAt: new Date(text(f, 'expires')).toISOString(),
    })}>
    <Field label="Updated announcement title"><input name="title" defaultValue={a.title} maxLength={160} required /></Field>
    <Field label="Updated announcement message"><textarea name="body" defaultValue={a.body} maxLength={4000} required /></Field>
    {!a.published && <>
      <Field label="Updated floor audience"><select name="floor" defaultValue={a.floorId || ''}><option value="">Entire building</option>
        {map.data?.floors.map(f => <option key={f.id} value={f.id}>{f.name}</option>)}</select></Field>
      <Field label="Updated role audience"><select name="role" defaultValue={a.targetRole || ''}><option value="">All roles</option>
        {['Resident', 'Technician', 'BuildingManager'].map(r => <option key={r}>{r}</option>)}</select></Field>
      <Field label="Updated publish time"><input name="publish" type="datetime-local" defaultValue={localTime(a.publishAt)} required /></Field>
    </>}
    <Field label="Updated expiry time"><input name="expires" type="datetime-local" defaultValue={localTime(a.expiresAt)} required /></Field>
    <p>Published audiences cannot be changed. Withdraw and recreate a notice to change its audience.</p>
  </ActionForm>
    <VersionedRemoval api={api} path={`/announcements/${a.id}`} version={a.version} title={`Withdraw announcement ${a.title}`}
      explanation="The notice will disappear for its audience and will not be republished. Its history is retained."
      onSuccess={refresh} submit="Withdraw" />
  </>;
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
        {n.kind.startsWith('work_order.') && <a href={workOrdersHref('', n.resourceId)}>Open repair</a>}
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
  const [selected, setSelected] = useState<{ account: Account; name: string }>();
  const [changingAccount, setChangingAccount] = useState<string>();
  const [statusError, setStatusError] = useState<unknown>();
  const [statusMessage, setStatusMessage] = useState('');
  const people = useLoad(() => permits(profile, 'Administrator') ? all<Person>(api, '/people') : Promise.resolve([]), [api, profile, revision]);
  async function changeAccountStatus(account: Account, name: string) {
    if (changingAccount) return;
    if (account.enabled && !window.confirm(`Disable ${name}'s account? This blocks application access without deleting their roles or records.`)) return;
    setChangingAccount(account.id); setStatusError(undefined); setStatusMessage('');
    try {
      await api(`/accounts/${account.id}/status`, 'PUT', { enabled: !account.enabled, version: account.version });
      setStatusMessage(`${name}'s account is now ${account.enabled ? 'disabled' : 'enabled'}.`);
      refresh();
    } catch (reason) { setStatusError(reason); }
    finally { setChangingAccount(undefined); }
  }
  if (!permits(profile, 'Administrator')) return <p>Administrator access is required.</p>;
  return <><h1>People & access</h1><p>Use the user list to manage roles or enable and disable accounts.</p>
    <ErrorMessage error={people.error || statusError} />
    {statusMessage && <p className="notice success" role="status">{statusMessage}</p>}
    <Collection<Account> api={api} revision={revision} path="/accounts" columns={['Person', 'Login', 'State', 'Actions']}>
      {a => {
        const name = people.data?.find(p => p.id === a.personId)?.displayName;
        return <><td>{name || (people.loading ? 'Loading name...' : 'Name unavailable')}</td>
          <td>{a.userName || 'Microsoft sign-in'}</td><td>{a.enabled ? 'Enabled' : 'Disabled'}</td>
          <td><button disabled={!name} aria-label={`Manage roles for ${name || 'user'}`}
            onClick={() => name && setSelected({ account: a, name })}>Manage roles</button>{' '}
            <button disabled={!name || !!changingAccount || a.id === profile.id}
              aria-label={`${a.enabled ? 'Disable' : 'Enable'} account for ${name || 'user'}`}
              onClick={() => name && changeAccountStatus(a, name)}>
              {changingAccount === a.id ? 'Saving...' : a.enabled ? 'Disable account' : 'Enable account'}</button>
            {a.id === profile.id && <small>You cannot disable your own account.</small>}
          </td></>;
      }}
    </Collection>
    {selected && <RoleEditor key={selected.account.id} account={selected.account} name={selected.name} buildings={buildings} onClose={() => setSelected(undefined)} />}
    {person && <div className="notice success">Created person: {person.displayName}
      <button onClick={refresh}>Refresh person choices</button></div>}
    <div className="form-grid">
      <ActionForm title="Create person" onSubmit={f => api('/people', 'POST', { displayName: text(f, 'name') })}
        onSuccess={value => { setPerson(value as Person); refresh(); }}>
        <Field label="Display name"><input name="name" required maxLength={120} /></Field>
      </ActionForm>
      {profile.localAccountsEnabled && <ActionForm title="Create local login" submit="Create login" onSuccess={refresh}
        onSubmit={f => api('/accounts/local', 'POST', {
          personId: text(f, 'person'), userName: text(f, 'username'), password: text(f, 'password'),
        })}>
        <p>Development only. Create the person first, create their login, then use the user list to grant roles. Existing passwords are never overwritten.</p>
        <Field label="Person for local login"><select name="person" required defaultValue={person?.id || ''}>
          <option value="">Choose a person</option>{people.data?.map(p => <option key={p.id} value={p.id}>{p.displayName}</option>)}</select></Field>
        <LocalLoginFields />
      </ActionForm>}
      <details><summary>Connect an Entra account (advanced Microsoft sign-in setup)</summary>
      <ActionForm title="Connect Entra account" onSuccess={refresh} onSubmit={f =>
        api('/accounts', 'POST', { personId: text(f, 'person'), objectId: text(f, 'object') })}>
        <Field label="Person"><select name="person" required><option value="">Choose a person</option>
          {people.data?.map(p => <option key={p.id} value={p.id}>{p.displayName}</option>)}</select></Field>
        <Field label="Entra user object ID (not the app client ID)"><input name="object" required /></Field>
      </ActionForm></details>
    </div>
  </>;
}

function LocalLoginFields() {
  return <><Field label="New username"><input name="username" required maxLength={64} pattern="[a-zA-Z0-9._-]+" autoComplete="off" /></Field>
    <Field label="New password"><input name="password" type="password" required minLength={8} maxLength={128} autoComplete="new-password" /></Field></>;
}

function RoleEditor({ account, name, buildings, onClose }: {
  account: Account; name: string; buildings: { id: string; name: string }[]; onClose: () => void;
}) {
  const { api, profile, revision, refresh } = useApplication();
  const dialog = useRef<HTMLDialogElement>(null);
  const [role, setRole] = useState<Role>('Resident');
  const [failure, setFailure] = useState<unknown>();
  const [revoking, setRevoking] = useState(false);
  const [editing, setEditing] = useState<string>();
  const [saved, setSaved] = useState(false);
  const grants = useLoad(() => api<RoleGrant[]>(`/accounts/${account.id}/roles`), [api, account.id, revision]);
  useEffect(() => {
    const element = dialog.current;
    if (!element) return;
    element.showModal();
    return () => element.close();
  }, []);
  const roleName = (value: Role) => value === 'BuildingManager' ? 'Building manager' : value;
  return <dialog ref={dialog} className="role-editor" aria-labelledby="role-editor-title" onCancel={onClose}>
    <div className="section-heading"><h2 id="role-editor-title">Manage roles for {name}</h2>
      <button type="button" onClick={onClose}>Close</button></div>
    <p>Roles combine permissions. Administrator access is global; other roles apply to a selected building.</p>
    {saved && <p className="notice success" role="status">Role changes saved.</p>}
    <ErrorMessage error={grants.error || failure} />
    <section aria-label="Assigned roles"><h3>Assigned roles</h3>
      {grants.loading && <p role="status">Loading assigned roles...</p>}
      {!grants.loading && !grants.error && grants.data?.length === 0 && <p>No roles assigned.</p>}
      {grants.data?.map(grant => {
        const scope = grant.buildingId === null ? 'Global' : buildings.find(b => b.id === grant.buildingId)?.name || 'Building name unavailable';
        const selfAdmin = account.id === profile.id && grant.role === 'Administrator';
        return <p key={grant.id}>{roleName(grant.role)} · {scope}{' '}
          <button disabled={selfAdmin || !account.enabled || revoking} aria-label={`Edit ${roleName(grant.role)} for ${scope}`}
            onClick={() => { setSaved(false); setEditing(grant.id); }}>Edit</button>
          <button disabled={selfAdmin || revoking} aria-label={`Revoke ${roleName(grant.role)} for ${scope}`} onClick={async () => {
            if (!window.confirm(`Revoke ${roleName(grant.role)} for ${name} (${scope})?`)) return;
            setFailure(undefined); setRevoking(true);
            try { await api(`/accounts/${account.id}/roles/${grant.id}`, 'DELETE'); refresh(); }
            catch (reason) { setFailure(reason); }
            finally { setRevoking(false); }
          }}>Revoke</button>{selfAdmin && <small>You cannot revoke your own administrator access.</small>}
        </p>;
      })}
    </section>
    {grants.data?.filter(grant => grant.id === editing).map(grant =>
      <RoleAssignmentEditor key={`${grant.id}-${grant.version}`} account={account} grant={grant} buildings={buildings} onSaved={() => {
        setEditing(undefined); setSaved(true); refresh();
      }} onCancel={() => setEditing(undefined)} />)}
    {account.enabled ? <ActionForm title="Grant Role" submit="Grant Role" onSuccess={refresh}
      onSubmit={f => api(`/accounts/${account.id}/roles`, 'POST', {
        role, buildingId: role === 'Administrator' ? null : text(f, 'building'),
      })}>
      <Field label="Role"><select value={role} onChange={e => setRole(e.target.value as Role)}>
        {(['Resident', 'Technician', 'BuildingManager', 'Administrator'] as const).map(r =>
          <option key={r} value={r}>{roleName(r)}</option>)}</select></Field>
      {role !== 'Administrator' && <Field label="Building"><select name="building" required><option value="">Choose building</option>
        {buildings.map(b => <option key={b.id} value={b.id}>{b.name}</option>)}</select></Field>}
    </ActionForm> : <p>This account is disabled. New roles cannot be granted.</p>}
  </dialog>;
}

function RoleAssignmentEditor({ account, grant, buildings, onSaved, onCancel }: {
  account: Account; grant: RoleGrant; buildings: { id: string; name: string }[]; onSaved: () => void; onCancel: () => void;
}) {
  const { api } = useApplication();
  const [role, setRole] = useState<Role>(grant.role);
  return <ActionForm title="Edit assigned role" submit="Save changes" onSuccess={onSaved} onSubmit={f => {
    if (!grant.version) throw new Error('Refresh the assigned roles before saving this change.');
    return api(`/accounts/${account.id}/roles/${grant.id}`, 'PUT', {
      role, buildingId: role === 'Administrator' ? null : text(f, 'building'), version: grant.version,
    });
  }}>
    <Field label="Assigned role"><select value={role} onChange={e => setRole(e.target.value as Role)}>
      {(['Resident', 'Technician', 'BuildingManager', 'Administrator'] as const).map(value => <option key={value} value={value}>
        {value === 'BuildingManager' ? 'Building manager' : value}</option>)}
    </select></Field>
    {role !== 'Administrator' && <Field label="Assigned building"><select name="building" defaultValue={grant.buildingId || ''} required>
      <option value="">Choose building</option>{buildings.map(building => <option key={building.id} value={building.id}>{building.name}</option>)}
    </select></Field>}
    <button type="button" onClick={onCancel}>Cancel changes</button>
  </ActionForm>;
}

export function AuditPage() {
  const { api, profile, buildingId, revision, download } = useApplication();
  const [error, setError] = useState<unknown>();
  const admin = permits(profile, 'Administrator');
  if (!readsBuilding(profile, buildingId) || (!buildingId && !admin)) return <p>Select a building you manage.</p>;
  return <><h1>Audit & export</h1><ErrorMessage error={error} />
    {buildingId && <button onClick={() => download(`/buildings/${buildingId}/work-orders.csv`, 'work-orders.csv').catch(setError)}>Download work-order CSV</button>}
    <Collection<Audit> api={api} path={`/audit${buildingId ? `?buildingId=${buildingId}` : ''}`} revision={revision} columns={['When', 'Action', 'Performed by']}>
      {a => <><td>{date(a.at)}</td><td>{a.action.replaceAll('.', ' ')}</td><td>{a.actorName || 'Name unavailable'}</td></>}
    </Collection></>;
}

export function SettingsPage() {
  const { api, profile, revision, refresh } = useApplication();
  const admin = permits(profile, 'Administrator');
  const reader = readsBuilding(profile);
  const policies = useLoad(() => reader ? api<Sla[]>('/settings/sla') : Promise.resolve([]), [api, reader, revision]);
  const catalog = useLoad(() => reader ? api<CatalogEntry[]>('/settings/catalog') : Promise.resolve([]), [api, reader, revision]);
  if (!reader) return <p>Administrator or building manager access is required.</p>;
  return <><h1>Service-level settings</h1><p>Elapsed-hour deadlines apply to new work. Changing a policy does not silently rewrite existing deadlines.</p>
    <ErrorMessage error={policies.error || catalog.error} />
    {!admin && <section className="card"><h2>SLA policies (read only)</h2>{policies.data?.map(s =>
      <p key={s.priority}>{s.priority}: {s.hours} hours; auto-close after {s.autoCloseHours} hours.</p>)}</section>}
    <div className="form-grid">{admin && policies.data?.map(s => <ActionForm key={s.priority}
      title={`${s.priority} priority`} onSuccess={refresh} onSubmit={f => api(`/settings/sla/${s.priority}`, 'PUT', {
        hours: number(f, 'hours'), autoCloseHours: number(f, 'auto'),
      })}>
      <Field label="Resolution deadline (hours)"><input name="hours" type="number" min="1" max="8760" required defaultValue={s.hours} /></Field>
      <Field label="Auto-close after resolution (hours)"><input name="auto" type="number" min="1" max="8760" required defaultValue={s.autoCloseHours} /></Field>
      <p>Repairs remain open for at least seven days after resolution so residents can reopen them, even if a shorter auto-close period is configured.</p>
    </ActionForm>)}</div>
    <section className="card"><h2>Categories and utility types</h2>{catalog.data?.map(c => <p key={c.id}>
      {c.kind}: {c.name} ({c.enabled ? 'Enabled' : 'Disabled'})
      {admin && <CatalogToggle entry={c} />}
    </p>)}</section>
    {admin && <ActionForm title="Add category or utility type" onSuccess={refresh} onSubmit={f =>
      api('/settings/catalog', 'POST', { kind: text(f, 'kind'), name: text(f, 'name'), enabled: true })}>
      <Field label="Configuration type"><select name="kind"><option value="Category">Maintenance category</option><option value="UtilityType">Utility type</option></select></Field>
      <Field label="Configuration name"><input name="name" required maxLength={30} /></Field>
    </ActionForm>}
  </>;
}

function CatalogToggle({ entry }: { entry: CatalogEntry }) {
  const { api, refresh } = useApplication();
  const [error, setError] = useState<unknown>();
  return <><button onClick={async () => {
    try { await api(`/settings/catalog/${entry.id}`, 'PUT', { kind: entry.kind, name: entry.name, enabled: !entry.enabled }); refresh(); }
    catch (reason) { setError(reason); }
  }}>{entry.enabled ? 'Disable' : 'Enable'} {entry.name}</button><ErrorMessage error={error} /></>;
}
