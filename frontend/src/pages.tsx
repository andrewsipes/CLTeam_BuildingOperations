import { post, put, read, readPage, remove, withBuilding, type PeriodUpdatePath, type ReadResult } from './workspace-api';
import React, { useEffect, useId, useOptimistic, useRef, useState, useTransition } from 'react';
import Link from 'next/link';
import { all, permits, readsBuilding, useApplication } from './context';
import { workOrdersHref } from './work-order-navigation';
import { workspaceUrl } from './workspace-navigation';
import { UnitAvailabilityEditor } from './unit-availability';
import { FloorMap, operationLabel } from './floor-map';
import { ServerRecords } from './server-records';
import { UnitDetail } from './unit-detail';
import { FloorLayoutEditor } from './floor-layout-editor';
import { UnitAttributes, unitAttributes } from './unit-form';
import { hasFixedUnitSize } from './layout-kind';
import { LeaseDocument } from './lease-document';
export { FloorMap } from './floor-map';
import { Account, Announcement, BuildingMap, BuildingStatus, CatalogEntry, Household, Role, RoleGrant } from './types';
import { ActionForm, Collection, date, ErrorMessage, Field, number, optional, text, today, useLoad, VersionedRemoval } from './ui';

export function useMap(retainOnRefresh = false) {
  const { api, buildingId, revision } = useApplication();
  return useLoad(() => buildingId ? read(api, `/buildings/${buildingId}/map`) : Promise.resolve(null), [api, buildingId, revision],
    retainOnRefresh && (([oldApi, oldBuilding]) => oldApi === api && oldBuilding === buildingId));
}
export function UnitOptions({ includeShared = true }: { includeShared?: boolean }) {
  const map = useMap();
  if (map.error) return <option value="">Unit lookup failed. Refresh the page.</option>;
  if (map.loading) return <option value="">Loading units...</option>;
  const units = map.data?.units.filter(u => includeShared || !u.isCommonSpace);
  return <><option value="">{units?.length === 0 ? 'No units available' : 'Select a unit'}</option>
    {units?.map(u => <option value={u.id} key={u.id}>{u.number}{u.isCommonSpace ? ' (shared)' : ''}</option>)}</>;
}

export function PropertiesPage() {
  const { profile, buildingId } = useApplication();
  return readsBuilding(profile, buildingId) ? <PropertyManagementPage /> :
    <p role="alert">Your role does not have access to property management.</p>;
}

export function BuildingMapPage({ unitId }: { unitId?: string } = {}) {
  return unitId ? <UnitDetail id={unitId} /> : <BuildingMapOverview />;
}

function BuildingMapOverview() {
  const { buildingId, buildings, refresh } = useApplication();
  const map = useMap(true);
  return <><h1>Floor map</h1><ErrorMessage error={map.error} />
    {!buildingId && <p>Select a building to view its map.</p>}
    {buildingId && map.loading && <p role="status">Loading floor map...</p>}
    {!!map.error && <button onClick={refresh}>Retry loading floor map</button>}
    {map.data && <FloorLayoutEditor key={buildingId} map={map.data} buildingName={buildings.find(building => building.id === buildingId)?.name} />}
  </>;
}

function PropertyManagementPage() {
  const { api, buildingId, buildings, profile, refresh } = useApplication();
  const map = useMap(true);
  const manager = readsBuilding(profile, buildingId);
  const selected = buildings.find(b => b.id === buildingId);
  return <><h1>Properties</h1>{selected && <p>{selected.name} · {selected.address}</p>}
    {selected && <dl><dt>Building contact</dt><dd>{selected.contact || 'Not recorded'}</dd>
      <dt>Building status</dt><dd>{selected.status || 'Not recorded'}</dd></dl>}
    <section aria-label="Property inventory">
      {!buildingId && <p>Select a building to view its inventory.</p>}
      {buildingId && map.loading && <p role="status">Loading property inventory...</p>}
      {!!map.error && <>
        <ErrorMessage error={map.error} />
        <button onClick={refresh}>Retry property inventory</button>
      </>}
      {map.data && <FloorMap map={map.data} inventory />}
      {buildingId && <UnitInventory map={map.data} key={buildingId} />}
    </section>
    {manager && <LeaseHistory />}
    <div className="form-grid">
      {permits(profile, 'Administrator') && <ActionForm title="Create building" onSuccess={refresh} onSubmit={f =>
        post(api, '/buildings', { name: text(f, 'name'), address: text(f, 'address'),
          ...buildingAttributes(f) })}>
        <Field label="Building name"><input name="name" required maxLength={120} /></Field>
        <Field label="Address"><input name="address" required maxLength={300} /></Field>
        <BuildingAttributes />
      </ActionForm>}
      {permits(profile, 'Administrator') && selected && <VersionedRemoval api={api} path={`/buildings/${selected.id}`}
        version={selected.version} title={`Delete unused building ${selected.name}`} onSuccess={refresh}
        explanation="Only unused buildings can be deleted. Remove empty floors and role assignments first. Operational and financial history cannot be deleted here." />}
      {manager && buildingId && <>
        <ActionForm key={`edit-${buildingId}`} title="Edit building" onSuccess={refresh} onSubmit={f =>
          put(api, `/buildings/${buildingId}`, { name: text(f, 'name'), address: text(f, 'address'),
            ...buildingAttributes(f) })}>
          <Field label="Name"><input name="name" defaultValue={selected?.name} required maxLength={120} /></Field>
          <Field label="Address"><input name="address" defaultValue={selected?.address} required maxLength={300} /></Field>
          <BuildingAttributes contact={selected?.contact} status={selected?.status} />
        </ActionForm>
        <ActionForm title="Add floor" onSuccess={refresh} onSubmit={f =>
          post(api, `/buildings/${buildingId}/floors`, { name: text(f, 'name'), number: number(f, 'number') })}>
          <Field label="Floor name"><input name="name" required maxLength={100} /></Field>
          <Field label="Floor number"><input name="number" type="number" required /></Field>
        </ActionForm>
        <ActionForm title="Add unit or shared space" onSuccess={refresh} onSubmit={f =>
          post(api, `/buildings/${buildingId}/units`, {
            floorId: text(f, 'floorId'), number: text(f, 'number'), area: number(f, 'area'),
            x: number(f, 'x'), y: number(f, 'y'), width: number(f, 'width'), height: number(f, 'height'),
            ...unitAttributes(f),
          })}>
          <Field label="Floor"><select name="floorId" required>
            <option value="">{map.loading ? 'Loading floors...' : map.error ? 'Floor lookup failed. Retry loading choices.' :
              map.data?.floors.length === 0 ? 'No floors available' : 'Select a floor'}</option>
            {map.data?.floors.map(f => <option value={f.id} key={f.id}>{f.name}</option>)}</select></Field>
          <Field label="Unit number or common-area label" errorKey="number"><input name="number" required maxLength={30} /></Field>
          <UnitAttributes />
          <Field label="Area (m²)" errorKey="area"><input name="area" type="number" min="0.0001" step="0.0001" max="1000000" required /></Field>
          <div className="inline-fields">{['x', 'y', 'width', 'height'].map((key, index) =>
            <Field label={`Map ${key}`} key={key}><input name={key} type="number" min={index < 2 ? 0 : '0.0001'} step="0.0001" max="1000000" defaultValue={index < 2 ? 0 : 90} required /></Field>)}</div>
        </ActionForm>
        <LayoutEditor />
      </>}
    </div></>;
}

function UnitInventory({ map }: { map?: BuildingMap | null }) {
  const { api, buildingId, revision } = useApplication();
  return <ServerRecords api={api} path={`/buildings/${buildingId}/units`} title="Unit inventory" revision={revision}
    sorts={[{ value: 'number', label: 'Unit number' }, { value: 'number-desc', label: 'Unit number descending' },
      { value: 'area', label: 'Smallest area' }, { value: 'area-desc', label: 'Largest area' }]}
    facets={[{ name: 'floor', parameter: 'floorId', disabled: !map,
      options: map?.floors.map(floor => ({ value: floor.id, label: floor.name })) ?? [] },
    { name: 'space', parameter: 'isCommonSpace', options: [{ value: 'false', label: 'Units' }, { value: 'true', label: 'Common areas' }] }]}
    columns={['Unit or common area', 'Area (m²)', 'Type', 'Rooms', 'Floor', 'Occupancy', 'Operation']}>
    {unit => {
      const status = map?.unitStatuses.find(status => status.unitId === unit.id);
      return <><td>{unit.number}</td><td>{unit.area}</td><td>{unit.isCommonSpace ? 'Common area' : unit.type || 'Not recorded'}</td>
        <td>{unit.isCommonSpace ? 'Not applicable' : unit.rooms ?? 'Not recorded'}</td>
        <td>{map?.floors.find(floor => floor.id === unit.floorId)?.name || 'Not recorded'}</td>
        <td>{unit.isCommonSpace ? 'Not applicable' : status?.occupancy || 'Not shared'}</td>
        <td>{operationLabel(status?.operationalState)}</td></>;
    }}
  </ServerRecords>;
}

const buildingStatuses = ['Active', 'Inactive'] as const;
function buildingAttributes(form: FormData) {
  const status = buildingStatuses.find(value => value === text(form, 'status'));
  if (!status) throw new Error('Select Active or Inactive.');
  return { contact: text(form, 'contact'), status };
}

function BuildingAttributes({ contact = '', status = 'Active' }: { contact?: string; status?: BuildingStatus }) {
  return <>
    <Field label="Contact"><input name="contact" defaultValue={contact} required maxLength={200} /></Field>
    <Field label="Status"><select name="status" defaultValue={status} required>
      {buildingStatuses.map(value => <option key={value}>{value}</option>)}
    </select></Field>
    <p>Building status does not set a unit&apos;s occupancy or repair state.</p>
  </>;
}

function LayoutEditor() {
  const { api, buildingId, profile, refresh } = useApplication();
  const map = useMap();
  const [unitId, setUnitId] = useState('');
  const [floorId, setFloorId] = useState('');
  const unit = map.data?.units.find(u => u.id === unitId);
  const floor = map.data?.floors.find(f => f.id === floorId);
  return <section className="card" aria-label="Floor and unit layout choices"><h2>Edit floors and unit layouts</h2>
    {map.loading && <p role="status">Loading floor and unit layout choices...</p>}
    <ErrorMessage error={map.error} />
    {!!map.error && <button type="button" onClick={refresh}>Retry floor and unit layout choices</button>}
    <Field label="Floor to edit"><select value={floorId} onChange={e => setFloorId(e.target.value)}>
      <option value="">{map.loading ? 'Loading floors...' : map.error ? 'Floor lookup failed. Retry loading choices.' :
        map.data?.floors.length === 0 ? 'No floors available' : 'Choose floor'}</option>
      {map.data?.floors.map(f => <option key={f.id} value={f.id}>{f.name}</option>)}
    </select></Field>
    {floor && <ActionForm key={floor.id} title="Edit floor" onSuccess={refresh} onSubmit={f =>
      put(api, `/buildings/${buildingId}/floors/${floor.id}`, { name: text(f, 'name'), number: number(f, 'number') })}>
      <Field label="Updated floor name"><input name="name" defaultValue={floor.name} required maxLength={100} /></Field>
      <Field label="Updated floor number"><input name="number" type="number" defaultValue={floor.number} required /></Field>
    </ActionForm>}
    {floor && <VersionedRemoval key={`delete-${floor.id}`} api={api} path={`/buildings/${buildingId}/floors/${floor.id}`}
      version={floor.version} title={`Delete empty floor ${floor.name}`} onSuccess={refresh}
      explanation="The floor must have no units or announcement history." />}
    <Field label="Unit to edit"><select value={unitId} onChange={e => setUnitId(e.target.value)}><UnitOptions /></select></Field>
    {unit && <ActionForm key={unit.id} title="Edit unit and layout" onSuccess={refresh} onSubmit={f =>
      put(api, `/buildings/${buildingId}/units/${unit.id}`, {
        floorId: text(f, 'floor'), number: text(f, 'number'), area: number(f, 'area'), x: number(f, 'x'), y: number(f, 'y'),
        width: number(f, 'width'), height: number(f, 'height'), ...unitAttributes(f),
      })}>
      <Field label="Updated unit floor" errorKey="floorId"><select name="floor" defaultValue={unit.floorId} required>
        {map.data?.floors.map(f => <option key={f.id} value={f.id}>{f.name}</option>)}</select></Field>
      <Field label="Updated unit number"><input name="number" defaultValue={unit.number} required maxLength={30} /></Field>
      <UnitAttributes unit={unit} />
      <Field label="Updated unit area (m²)" errorKey="area"><input name="area" type="number" defaultValue={unit.area} min="0.0001" step="0.0001" max="1000000" required /></Field>
      {(['x', 'y', 'width', 'height'] as const).map((key, index) =>
        <Field label={`Updated map ${key}`} key={key}><input name={key} type="number" defaultValue={unit[key]}
          min={index < 2 ? 0 : '0.0001'} step="0.0001" max="1000000"
          readOnly={index >= 2 && hasFixedUnitSize(unit)} required /></Field>)}
    </ActionForm>}
    {unit && permits(profile, 'BuildingManager', buildingId) &&
      <UnitAvailabilityEditor key={`${buildingId}-${unit.id}`} buildingId={buildingId} unitId={unit.id} />}
    {unit && <VersionedRemoval key={`delete-${unit.id}`} api={api} path={`/buildings/${buildingId}/units/${unit.id}`}
      version={unit.version} title={`Delete unit ${unit.number}`} onSuccess={refresh}
      explanation="Remove this unit from the layout and the rest of the active app. Lease and other history is kept. New work orders and assignments are blocked until you restore the original unit. Resolve active records and unissued lease billing first." />}
  </section>;
}

function LeaseHistory() {
  const { api, revision, buildingId, profile } = useApplication();
  const [unit, setUnit] = useState('');
  const [includeArchived, setIncludeArchived] = useState(false);
  const [historyAttempt, setHistoryAttempt] = useState(0);
  const map = useMap(true);
  const history = useLoad(() => buildingId && includeArchived ?
    all(api, `/buildings/${buildingId}/units?includeArchived=true`) : Promise.resolve([]), [api, buildingId, revision, includeArchived, historyAttempt]);
  const units = includeArchived ? history.data : map.data?.units;
  const selected = units?.find(u => u.id === unit);
  const safeUnit = selected?.id || '';
  const residential = selected && !selected.isCommonSpace;
  const manager = permits(profile, 'BuildingManager', buildingId) && !selected?.deletedAt;
  return <section className="card"><h2>Ownership, lease and occupancy history</h2>
    <label><input type="checkbox" checked={includeArchived} onChange={event => setIncludeArchived(event.target.checked)} />Include removed units in history</label>
    {includeArchived && history.loading && <p role="status">Loading unit history lookup...</p>}
    <ErrorMessage error={includeArchived ? history.error : map.error} />
    {includeArchived && !!history.error && <button type="button" onClick={() => setHistoryAttempt(value => value + 1)}>Retry unit history lookup</button>}
    <Field label="View history for unit"><select value={safeUnit} onChange={e => setUnit(e.target.value)}>
      <option value="">{(includeArchived ? history.loading : map.loading) ? 'Loading units...' :
        (includeArchived ? history.error : map.error) ? 'Unit lookup failed. Refresh the page.' :
        units?.length === 0 ? 'No units available' : 'Select a unit'}</option>
      {units?.map(u => <option key={u.id} value={u.id}>{u.number}{u.isCommonSpace ? ' (shared)' : ''}{u.deletedAt ? ` (removed; ${u.id})` : ''}</option>)}
    </select></Field>
    {selected?.deletedAt && <p>This unit was removed from active use. Its history is retained. Use Restore removed unit in the floor layout editor to reactivate the original record.</p>}
    {safeUnit && residential && <h3>Leases</h3>}
    {safeUnit && residential && <LeaseChangeFeedback key={`${buildingId}:${safeUnit}:${manager}`}>{report =>
      <Collection api={api} revision={revision} path={`/units/${safeUnit}/leases`} retainOnRefresh
        columns={['Household', 'From', 'Until (exclusive)', 'Monthly rent', 'State']}>
      {l => <><td>{l.householdName}</td><td>{l.from}</td><td>{l.until}</td><td><LeaseAmounts lease={l} /></td>
        <td><LeaseActions lease={l} manager={manager} fallback="Recorded" report={report} />
          <LeaseDocument leaseId={l.id} /></td></>}
    </Collection>}</LeaseChangeFeedback>}
    {safeUnit && <h3>Ownership records</h3>}
    {safeUnit && <p>Each owner has a separate dated record. Multiple owners may hold the same unit at the same time. End dates are exclusive; a blank end is open-ended.</p>}
    {safeUnit && <Collection api={api} revision={revision}
      path={`/units/${safeUnit}/owners`} columns={['Owner', 'From', 'Until (exclusive)']}>
      {o => <><td>{o.personName}</td><td>{o.from}</td><td>{o.until || 'Open-ended'}
        {manager && <details><summary>Change ownership dates</summary>
          <PeriodEditor title={`Ownership for ${o.personName}`} path={`/units/${safeUnit}/owners/${o.id}`} period={o} />
        </details>}</td></>}
    </Collection>}
    {safeUnit && residential && readsBuilding(profile, buildingId) && <Collection api={api} revision={revision}
      path={`/units/${safeUnit}/occupancy`} columns={['Household', 'Occupied from', 'Until (exclusive)']}>
      {o => <><td>{o.householdName}</td><td>{o.from}</td><td>{o.until || 'Open-ended'}
        {manager && <details><summary>Change occupancy dates</summary>
          <PeriodEditor title={`Occupancy for ${o.householdName}`} path={`/leases/${o.leaseId}/occupancy/${o.id}`} period={o} />
        </details>}</td></>}
    </Collection>}
  </section>;
}

type LeaseHistoryItem = ReadResult<`/units/${string}/leases`>['items'][number];
type LeaseChangeResult = { message: string; error?: unknown };
type ReportLeaseChange = (result: LeaseChangeResult | undefined) => void;

function LeaseChangeFeedback({ children }: { children: (report: ReportLeaseChange) => React.ReactNode }) {
  const [result, report] = useState<LeaseChangeResult>();
  const feedback = useRef<HTMLDivElement>(null);
  useEffect(() => { if (result) feedback.current?.focus(); }, [result]);
  return <>
    {result && <div ref={feedback} tabIndex={-1} role="group" aria-label="Lease action result">
      {result.error ? <><p>{result.message}</p><ErrorMessage error={result.error} /></> :
        <p className="notice success" role="status">{result.message}</p>}
    </div>}
    {children(report)}
  </>;
}

function LeaseActions({ lease, manager, fallback, report }: {
  lease: LeaseHistoryItem; manager: boolean; fallback: string; report: ReportLeaseChange;
}) {
  const now = today();
  if (lease.originalUntil) return <>{lease.until <= now ? 'Terminated' : 'Termination scheduled'}
    <p>Original end: {lease.originalUntil}</p>
    {manager && lease.terminationReason && <p className="preserve">Reason: {lease.terminationReason}</p>}</>;
  if (lease.endedAt) return <>Ended</>;
  return <>{lease.cancelled ? 'Cancelled' : fallback}
    {manager && <details><summary>Change lease</summary><LeaseEditor key={lease.version} lease={lease} /></details>}
    {manager && !lease.cancelled && lease.from <= now && lease.until > now &&
      <details><summary>Terminate lease early</summary><LeaseTerminationForm key={lease.version} lease={lease} report={report} /></details>}</>;
}

function LeaseTerminationForm({ lease, report }: { lease: LeaseHistoryItem; report: ReportLeaseChange }) {
  const { api, refresh } = useApplication();
  return <ActionForm title={`Terminate lease for ${lease.householdName}`} submit="Terminate lease" destructive
    onError={error => report({ message: `Could not terminate the lease for ${lease.householdName}.`, error })}
    onSuccess={refresh} onSubmit={async f => {
      report(undefined);
      const effectiveOn = text(f, 'effectiveOn');
      await post(api, `/leases/${lease.id}/terminate`, {
        effectiveOn, reason: text(f, 'reason').trim(), version: lease.version,
      });
      report({ message: `Termination recorded for ${lease.householdName}, effective ${effectiveOn}.` });
    }}>
    <p>The effective date is the first day the lease no longer reserves the unit. This action cannot be undone.</p>
    <Field label="Termination effective date"><input name="effectiveOn" type="date" min={today()} required /></Field>
    <Field label="Termination reason"><textarea name="reason" maxLength={400} required /></Field>
  </ActionForm>;
}

function LeaseEditor({ lease }: { lease: LeaseHistoryItem }) {
  const { api, refresh } = useApplication();
  return <ActionForm title={`Edit lease for ${lease.householdName}`} onSuccess={refresh} onSubmit={f =>
    put(api, `/leases/${lease.id}`, {
      from: text(f, 'from'), until: text(f, 'until'), monthlyRent: number(f, 'rent'), cancelled: f.get('cancelled') === 'on', version: lease.version,
    })}>
    <Field label="Updated lease start"><input name="from" type="date" defaultValue={lease.from} required /></Field>
    <Field label="Updated lease end (exclusive)"><input name="until" type="date" defaultValue={lease.until} required /></Field>
    <Field label="Updated monthly rent" errorKey="monthlyRent"><input name="rent" type="number" defaultValue={lease.monthlyRent} min="0" max="100000000" step="0.0001" required /></Field>
    <Field label="Cancel lease"><input name="cancelled" type="checkbox" defaultChecked={lease.cancelled} /></Field>
    <p>To end a tenancy, set its end date. Issued rent and periods cannot be changed or cancelled; records are retained.</p>
  </ActionForm>;
}

function PeriodEditor({ title, path, period }: { title: string; path: PeriodUpdatePath; period: { from: string; until: string | null; version: string } }) {
  const { api, refresh } = useApplication();
  return <ActionForm title={title} onSuccess={refresh} onSubmit={f =>
    put(api, path, { from: text(f, 'from'), until: optional(f, 'until'), version: period.version })}>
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
  const people = useLoad(() => buildingId && manager ? all(api, `/buildings/${buildingId}/people`) : Promise.resolve([]),
    [api, buildingId, manager, revision]);
  const residents = useLoad(() => buildingId && manager ? all(api, `/buildings/${buildingId}/residents`) : Promise.resolve([]),
    [api, buildingId, manager, revision]);
  const households = useLoad(() => buildingId && manager ? all(api, `/buildings/${buildingId}/households`) : Promise.resolve([]),
    [api, buildingId, manager, revision]);
  const leases = useLoad(() => buildingId && manager ? all(api, `/buildings/${buildingId}/leases`) : Promise.resolve([]),
    [api, buildingId, manager, revision]);
  const householdChoices = [...(households.data || []), ...(createdHousehold && !households.data?.some(h => h.id === createdHousehold.id) ? [createdHousehold] : [])];
  const occupancyLeases = leases.data?.filter(l => !l.cancelled);
  const [editingPersonId, setEditingPersonId] = useState('');
  const editingPerson = people.data?.find(p => p.id === editingPersonId);
  const personOptions = <><option value="">{people.loading ? 'Loading people...' : people.error ? 'People lookup failed. Retry loading choices.' :
    people.data?.length === 0 ? 'No people available' : 'Choose a person'}</option>
    {people.data?.map(p => <option key={p.id} value={p.id}>{p.displayName}</option>)}</>;
  const residentOptions = <><option value="">{residents.loading ? 'Loading residents...' : residents.error ? 'Resident lookup failed. Retry loading choices.' :
    residents.data?.length === 0 ? 'No residents available' : 'Choose a resident'}</option>
    {residents.data?.map(p => <option key={p.id} value={p.id}>{p.displayName}</option>)}</>;
  const householdOptions = <><option value="">{households.loading ? 'Loading households...' : households.error ? 'Household lookup failed. Retry loading choices.' :
    householdChoices.length === 0 ? 'No households available' : 'Choose a household'}</option>
    {householdChoices.map(h => <option key={h.id} value={h.id}>{h.name}</option>)}</>;
  if (!buildingId || !(readsBuilding(profile, buildingId) || permits(profile, 'Resident', buildingId)))
    return <p>Select an authorized building to view resident records.</p>;
  return <><h1>Residents & leases</h1>
    {manager && <>
      {(people.loading || residents.loading || households.loading || leases.loading) &&
        <p role="status">Loading choices for resident and lease forms...</p>}
      <ErrorMessage error={people.error} />
      <ErrorMessage error={residents.error} />
      <ErrorMessage error={households.error} />
      <ErrorMessage error={leases.error} />
      {!!(people.error || residents.error || households.error || leases.error) &&
        <button type="button" onClick={refresh}>Retry resident and lease choices</button>}
      {households.data && householdChoices.length === 0 && <p>No households available for lease forms.</p>}
    </>}
    {readsBuilding(profile, buildingId) && <section className="card" aria-labelledby="existing-leases-title">
      <h2 id="existing-leases-title">Existing leases</h2>
      <p>View recorded leases with the residents linked to each household during the lease period. End dates are exclusive.</p>
      <LeaseChangeFeedback key={`${buildingId}:${manager}`}>{report =>
      <Collection api={api} revision={revision} path={`/buildings/${buildingId}/leases`} retainOnRefresh
        columns={['Residents', 'Household', 'Unit', 'From', 'Until (exclusive)', 'Monthly rent', 'Date status']}>
        {l => <><td>{l.residentNames.length ? l.residentNames.join(', ') : 'No household members recorded for this lease'}</td>
          <td>{l.householdName}</td><td>{l.unitNumber}</td><td>{l.from}</td><td>{l.until}</td><td><LeaseAmounts lease={l} /></td>
          <td><LeaseActions lease={l} manager={manager} report={report}
            fallback={l.from > today() ? 'Upcoming' : l.until <= today() ? 'Expired (awaiting Ended)' : 'Current'} />
            {manager && <LeaseNotes notes={l.notes} />}
            <LeaseDocument leaseId={l.id} />
            <RenewalLink previousLeaseId={l.previousLeaseId} />
            {manager && !l.cancelled && <details><summary>Draft renewal for unit {l.unitNumber}</summary>
              <LeaseRenewalForm buildingId={buildingId} lease={l} report={report} />
            </details>}</td></>}
      </Collection>}</LeaseChangeFeedback>
    </section>}
    {manager && <LeaseDrafts key={buildingId} buildingId={buildingId} />}
    <Collection api={api} revision={revision} path={`/buildings/${buildingId}/people`} columns={['Person', 'Email', 'Phone']}>
      {p => <><td>{p.displayName}</td><td>{p.email}</td><td>{p.phone}</td></>}
    </Collection>
    <Collection api={api} revision={revision} path={`/buildings/${buildingId}/residents`} columns={['Resident']}>
      {p => <td>{p.displayName}</td>}
    </Collection>
    {!readsBuilding(profile, buildingId) && permits(profile, 'Resident', buildingId) && <LeaseHistory />}
    {created && <section className="notice success" role="status">Move-in recorded. Use Invite resident access below to create a login.</section>}
    {manager && <div className="form-grid">
      <ActionForm title="Create building person" onSuccess={refresh} onSubmit={f =>
        post(api, `/buildings/${buildingId}/people`, {
          displayName: text(f, 'name'), email: text(f, 'email'), phone: text(f, 'phone'),
        })}>
        <Field label="New person's display name" errorKey="displayName"><input name="name" required maxLength={120} /></Field>
        <PersonContactFields />
      </ActionForm>
      {profile.localAccountsEnabled && <ActionForm title="Invite resident with local login" submit="Create resident login" onSuccess={refresh}
        onSubmit={f => post(api, `/buildings/${buildingId}/resident-invitations/local`, {
          personId: text(f, 'person'), userName: text(f, 'username'), password: text(f, 'password'),
        })}>
        <p>Development only. Creates a new resident account for this building; no email is sent. Existing accounts must use their current login.</p>
        <Field label="Resident for local login" errorKey="personId"><select name="person" required defaultValue={created?.personId || ''}>
          {residentOptions}</select></Field>
        <LocalLoginFields />
      </ActionForm>}
      <details><summary>Invite resident access (advanced Microsoft sign-in setup)</summary>
      <ActionForm key={created?.personId || 'existing'} title="Invite resident access" onSuccess={refresh} onSubmit={f =>
        post(api, `/buildings/${buildingId}/resident-invitations`, { personId: text(f, 'person'), objectId: text(f, 'object') })}>
        <p>Provision Resident access for an existing resident of this building. No email is sent. The resident signs in with their Entra account.</p>
        <Field label="Resident to invite" errorKey="personId"><select name="person" required defaultValue={created?.personId || ''}>
          {residentOptions}</select></Field>
        <Field label="Resident Entra object ID" errorKey="objectId"><input name="object" required /></Field>
      </ActionForm></details>
      <section className="card">
        <Field label="Person to update"><select name="person" value={editingPerson?.id || ''}
          onChange={event => setEditingPersonId(event.target.value)}>{personOptions}</select></Field>
        {editingPerson && <PersonEditor person={editingPerson} path={`/buildings/${buildingId}/people/${editingPerson.id}`} />}
      </section>
      {householdChoices.some(h => h.id === existingHousehold) && <section className="card"><h3>Household membership dates</h3>
        <ActionForm title="Rename selected household" onSuccess={refresh} onSubmit={f =>
          put(api, `/households/${existingHousehold}`, {
            name: text(f, 'name'), version: householdChoices.find(h => h.id === existingHousehold)!.version,
          })}>
          <Field label="Updated household name"><input name="name" required maxLength={120}
            key={existingHousehold} defaultValue={householdChoices.find(h => h.id === existingHousehold)?.name} /></Field>
        </ActionForm>
        <Collection api={api} revision={revision} path={`/households/${existingHousehold}/members`}>
          {m => <details><summary>{m.personName}: {m.from} to {m.until || 'Open-ended'}</summary>
            <PeriodEditor title={`Membership for ${m.personName}`} path={`/households/${existingHousehold}/members/${m.id}`} period={m} />
          </details>}
        </Collection>
      </section>}
      <ActionForm title="Create building household" onSubmit={f =>
        post(api, '/households', { buildingId, name: text(f, 'name') })}
        onSuccess={household => { setCreatedHousehold(household); setExistingHousehold(household.id); refresh(); }}>
        <Field label="New household name"><input name="name" required maxLength={120} /></Field>
      </ActionForm>
      <ActionForm title="Add household member" onSuccess={refresh} onSubmit={f =>
        post(api, `/households/${text(f, 'household')}/members`, {
          personId: text(f, 'person'), from: text(f, 'from'), until: optional(f, 'until'),
        })}>
        <Field label="Household for member"><select name="household" required value={existingHousehold} onChange={e => setExistingHousehold(e.target.value)}>{householdOptions}</select></Field>
        <Field label="Household member" errorKey="personId"><select name="person" required>{personOptions}</select></Field>
        <Field label="Member from"><input name="from" type="date" defaultValue={today()} required /></Field>
        <Field label="Member until"><input name="until" type="date" /></Field>
      </ActionForm>
      <ActionForm title="Move in a new resident" onSuccess={refresh} onSubmit={async f => {
        const value = await post(api, `/buildings/${buildingId}/residents`, {
          unitId: text(f, 'unitId'), displayName: text(f, 'displayName'), householdName: text(f, 'householdName'),
          email: text(f, 'email'), phone: text(f, 'phone'),
          from: text(f, 'from'), until: text(f, 'until'), monthlyRent: number(f, 'rent'),
          terms: leaseTerms(f),
        });
        setCreated(value);
        return value;
      }}>
        <p>Move-in records the lease immediately.</p>
        <Field label="Resident name"><input name="displayName" required maxLength={120} /></Field>
        <PersonContactFields />
        <Field label="Household name"><input name="householdName" required maxLength={120} /></Field>
        <LeaseFields />
      </ActionForm>
      <ActionForm title="Draft a lease for an existing household" submit="Save draft" onSuccess={refresh} onSubmit={f =>
        post(api, `/buildings/${buildingId}/lease-drafts`, {
          unitId: text(f, 'unitId'), householdId: text(f, 'householdId'),
          from: text(f, 'from'), until: text(f, 'until'), monthlyRent: number(f, 'rent'),
          terms: leaseTerms(f),
        })}>
        <Field label="Household to lease to"><select name="householdId" required value={existingHousehold} onChange={e => setExistingHousehold(e.target.value)}>{householdOptions}</select></Field>
        <LeaseFields rentStep="0.0001" />
      </ActionForm>
      <ActionForm title="Record unit ownership" onSuccess={refresh} onSubmit={f => post(api, `/units/${text(f, 'unitId')}/owners`, {
        personId: text(f, 'personId'), from: text(f, 'from'), until: optional(f, 'until'),
      })}>
        <Field label="Unit"><select name="unitId" required><UnitOptions /></select></Field>
        <Field label="Owner"><select name="personId" required>{personOptions}</select></Field>
        <Field label="From"><input type="date" name="from" required defaultValue={today()} /></Field>
        <Field label="Until (optional, exclusive)"><input type="date" name="until" /></Field>
      </ActionForm>
      <ActionForm title="Record occupancy history" onSuccess={refresh} onSubmit={f => post(api, `/leases/${text(f, 'lease')}/occupancy`, {
        from: text(f, 'from'), until: optional(f, 'until'),
      })}>
        <Field label="Lease"><select name="lease" required>
          <option value="">{leases.loading ? 'Loading leases...' : leases.error ? 'Lease lookup failed. Retry loading choices.' :
            occupancyLeases?.length === 0 ? 'No leases available for occupancy' : 'Choose a lease'}</option>
          {occupancyLeases?.map(l => <option key={l.id} value={l.id}>
            Unit {l.unitNumber} · {l.householdName} · {l.from} to {l.until}</option>)}</select></Field>
        <Field label="Occupied from"><input name="from" type="date" defaultValue={today()} required /></Field>
        <Field label="Occupied until (optional, exclusive)"><input name="until" type="date" /></Field>
      </ActionForm>
    </div>}
    {created && <button onClick={() => setExistingHousehold(created.householdId)}>Use new household for another lease</button>}
  </>;
}
type LeaseDraft = ReadResult<`/buildings/${string}/lease-drafts`>['items'][number];
const draftRent = new Intl.NumberFormat('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 4 });

function RenewalLink({ previousLeaseId }: { previousLeaseId?: string | null }) {
  return previousLeaseId ? <details><summary>Linked renewal</summary>
    <p className="preserve">Previous lease reference: {previousLeaseId}</p></details> : null;
}

function LeaseRenewalForm({ buildingId, lease, report }: {
  buildingId: string; lease: ReadResult<`/buildings/${string}/leases`>['items'][number]; report: ReportLeaseChange;
}) {
  const { api, refresh } = useApplication();
  return <ActionForm title={`Draft renewal for ${lease.householdName}, unit ${lease.unitNumber}, lease ending ${lease.until}`}
    submit="Save renewal draft"
    onSuccess={() => { report({ message: `Renewal draft saved for unit ${lease.unitNumber}.` }); refresh(); }}
    onError={error => report({ message: `Could not save the renewal draft for unit ${lease.unitNumber}.`, error })}
    onSubmit={f => {
      report(undefined);
      return post(api, `/buildings/${buildingId}/leases/${lease.id}/renewal-drafts`, {
        from: text(f, 'from'), until: text(f, 'until'), monthlyRent: number(f, 'rent'), terms: leaseTerms(f),
        continueMemberships: f.get('continueMemberships') === 'on',
      });
    }}>
    <p>This draft keeps the same unit and household. It does not change the existing lease and must be activated separately.</p>
    <Field label="Renewal start"><input key={lease.until} name="from" type="date" min={lease.until} defaultValue={lease.until} required /></Field>
    <Field label="Renewal end (exclusive)"><input name="until" type="date" required /></Field>
    <Field label="Renewal monthly rent" errorKey="monthlyRent"><input name="rent" type="number" min="0"
      max="100000000" step="0.0001" defaultValue={lease.monthlyRent} required /></Field>
    <LeaseTermsFields currency={lease.currency ?? undefined} />
    <Field label="Continue memberships ending with this lease"><input name="continueMemberships" type="checkbox" /></Field>
    <p>On activation, add a new period for eligible household members whose membership ends with the previous lease.
      Existing and already planned membership periods are not changed.</p>
  </ActionForm>;
}

type DraftCommand = 'activate' | 'cancel';

function LeaseDrafts({ buildingId }: { buildingId: string }) {
  const { api, revision, refresh } = useApplication();
  const path = `/buildings/${buildingId}/lease-drafts` as const;
  const inFlight = useRef(new Set<string>());
  const [pending, setPending] = useState<ReadonlySet<string>>(new Set());
  const [result, setResult] = useState<{ unitNumber: string; terms: string; command: DraftCommand; outcome: 'success' } |
    { terms: string; command: DraftCommand; outcome: 'error'; error: unknown }>();
  const feedback = useRef<HTMLDivElement>(null);
  useEffect(() => { if (result) feedback.current?.focus(); }, [result]);

  async function submitDraft(draft: LeaseDraft, terms: string, command: DraftCommand) {
    if (inFlight.current.has(draft.id)) return;
    inFlight.current.add(draft.id);
    setPending(new Set(inFlight.current));
    setResult(undefined);
    try {
      if (command === 'activate') await post(api, `${path}/${draft.id}/activate`);
      else await post(api, `${path}/${draft.id}/cancel`);
      setResult({ unitNumber: draft.unitNumber, terms, command, outcome: 'success' });
      refresh();
    } catch (error) {
      setResult({ terms, command, outcome: 'error', error });
    } finally {
      inFlight.current.delete(draft.id);
      setPending(new Set(inFlight.current));
    }
  }

  return <section className="card" aria-labelledby="lease-drafts-title">
    <h2 id="lease-drafts-title">Lease drafts</h2>
    <p>Drafts do not reserve a unit. Activate a draft to record the lease for the selected dates.</p>
    {result && <div ref={feedback} tabIndex={-1} role="group"
      aria-label={`${result.command === 'activate' ? 'Activation' : 'Cancellation'} result for ${result.terms}`}>
      {result.outcome === 'success' ? <p className="notice success" role="status">
        {result.command === 'activate' ? 'Lease activated' : 'Draft cancelled'} for unit {result.unitNumber}.
      </p> : <><p>Could not {result.command} {result.terms}.</p><ErrorMessage error={result.error} /></>}
    </div>}
    <Collection api={api} revision={revision} path={path}
      columns={['Household', 'Unit', 'From', 'Until (exclusive)', 'Monthly rent', 'Actions']}>
      {draft => {
        const rent = [draft.currency, draftRent.format(draft.monthlyRent)].filter(Boolean).join(' ');
        const terms = `${draft.householdName}, unit ${draft.unitNumber}, ${draft.from} to ${draft.until}, monthly rent ${rent}`;
        const busy = pending.has(draft.id);
        return <><td>{draft.householdName}</td><td>{draft.unitNumber}</td><td>{draft.from}</td>
          <td>{draft.until}</td><td><LeaseAmounts lease={draft} /></td>
          <td><RenewalLink previousLeaseId={draft.previousLeaseId} />
            {draft.cancelledAt ? <>Cancelled<LeaseNotes notes={draft.notes} /></> :
              <details><summary>Review draft for unit {draft.unitNumber}</summary>
                <LeaseNotes notes={draft.notes} />
                {draft.continueMemberships && <p>Memberships ending with the previous lease are set to continue on activation.</p>}
                {(['activate', 'cancel'] as const).map(command => {
                  const label = command === 'activate' ? 'Activate lease' : 'Cancel draft';
                  const title = `${label} for ${terms}`;
                  return <section key={command} className="card"><h3>{title}</h3>
                    <form aria-label={title} aria-busy={busy} onSubmit={event => {
                      event.preventDefault();
                      void submitDraft(draft, terms, command);
                    }}>
                      <p>{command === 'activate' ? 'The end date is exclusive.' : 'Cancelled drafts stay in history and cannot be activated.'}</p>
                      <button type="submit" className={command === 'activate' ? 'primary' : 'danger'} disabled={busy}>
                        {busy ? 'Working...' : label}</button>
                    </form>
                  </section>;
                })}
              </details>}</td></>;
      }}
    </Collection>
  </section>;
}

function LeaseFields({ rentStep = '0.01' }: { rentStep?: string }) {
  return <><Field label="Residential unit"><select name="unitId" required><UnitOptions includeShared={false} /></select></Field>
    <Field label="Lease start"><input name="from" type="date" defaultValue={today()} required /></Field>
    <Field label="Lease end (exclusive)"><input name="until" type="date" required /></Field>
    <Field label="Monthly rent" errorKey="monthlyRent"><input name="rent" type="number" min="0" max="100000000" step={rentStep} required /></Field>
    <LeaseTermsFields /></>;
}

function LeaseTermsFields({ currency }: { currency?: string }) {
  return <><Field label="Currency code" errorKey="terms.currency"><input name="currency" defaultValue={currency} placeholder="EUR" pattern="[A-Za-z]{3}" maxLength={3} required /></Field>
    <Field label="Agreed deposit (optional)" errorKey="terms.deposit"><input name="deposit" type="number" min="0" max="100000000" step="0.0001" /></Field>
    <p>The deposit uses the same currency as rent. Recording it does not collect or bill it.</p>
    <Field label="Manager notes (optional)" errorKey="terms.notes"><textarea name="notes" maxLength={1000} /></Field>
    <p>Only managers for this building can read these notes. Do not include sensitive personal information.</p></>;
}

function leaseTerms(form: FormData) {
  const deposit = optional(form, 'deposit');
  return { currency: text(form, 'currency').trim(), deposit: deposit === null ? null : Number(deposit),
    notes: optional(form, 'notes') };
}

function LeaseAmounts({ lease }: { lease: { monthlyRent: number; currency?: string | null; deposit?: number | null } }) {
  return <><span>{lease.currency ? `${lease.currency} ` : ''}{draftRent.format(lease.monthlyRent)}</span>
    {!lease.currency && <small className="muted"> Currency not recorded</small>}
    {lease.deposit != null && <div>Deposit: {lease.currency} {draftRent.format(lease.deposit)}</div>}</>;
}

function LeaseNotes({ notes }: { notes?: string | null }) {
  return notes ? <details><summary>Manager notes</summary><p className="preserve">{notes}</p></details> : null;
}

export function AnnouncementsPage() {
  const { api, buildingId, profile, revision, refresh } = useApplication();
  return <><h1>Announcements</h1>
    <Collection api={api} revision={revision} path={withBuilding('/announcements', buildingId)}>
      {a => <article className="card"><h2>{a.title}</h2><p className="preserve">{a.body}</p>
        <small>{date(a.publishAt)} to {date(a.expiresAt)} · {a.expired ? 'Expired / withdrawn' : a.published ? 'Published' : 'Scheduled'}</small>
        {!a.expired && readsBuilding(profile, a.buildingId) && <details><summary>Edit or withdraw announcement</summary><AnnouncementEditor announcement={a} /></details>}
      </article>}
    </Collection>
    {buildingId && readsBuilding(profile, buildingId) && <ActionForm title="Schedule announcement" onSuccess={refresh}
      onSubmit={f => post(api, '/announcements', {
        buildingId, floorId: optional(f, 'floor'), targetRole: announcementRole(f), title: text(f, 'title'), body: text(f, 'body'),
        publishAt: new Date(text(f, 'publish')).toISOString(), expiresAt: new Date(text(f, 'expires')).toISOString(),
      })}>
      <Field label="Title"><input name="title" required maxLength={160} /></Field>
      <Field label="Message"><textarea name="body" required maxLength={4000} /></Field>
      <AnnouncementFloorField buildingId={buildingId} label="Floor audience" />
      <Field label="Role audience" errorKey="targetRole"><select name="role"><option value="">All roles</option>
        {['Resident', 'Technician', 'BuildingManager'].map(r => <option key={r}>{r}</option>)}</select></Field>
      <Field label="Publish at (your local time)" errorKey="publishAt"><input name="publish" type="datetime-local" required /></Field>
      <Field label="Expires at (your local time)" errorKey="expiresAt"><input name="expires" type="datetime-local" required /></Field>
      <p className="muted">The scheduler publishes and expires announcements within its next 30-second tick.</p>
    </ActionForm>}</>;
}

function announcementRole(form: FormData): Role | null {
  const role = optional(form, 'role');
  if (role === null || role === 'Administrator' || role === 'BuildingManager' || role === 'Technician' || role === 'Resident') return role;
  throw new Error('Select a valid announcement audience.');
}

function AnnouncementEditor({ announcement: a }: { announcement: Announcement }) {
  const { api, refresh } = useApplication();
  const localTime = (value: string) => {
    const instant = new Date(value);
    return new Date(instant.getTime() - instant.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
  };
  return <><ActionForm title={`Edit announcement ${a.title}`} onSuccess={refresh} onSubmit={f =>
    put(api, `/announcements/${a.id}`, {
      title: text(f, 'title'), body: text(f, 'body'), version: a.version,
      floorId: a.published ? a.floorId : optional(f, 'floor'), targetRole: a.published ? a.targetRole : announcementRole(f),
      publishAt: a.published ? a.publishAt : new Date(text(f, 'publish')).toISOString(),
      expiresAt: new Date(text(f, 'expires')).toISOString(),
    })}>
    <Field label="Updated announcement title"><input name="title" defaultValue={a.title} maxLength={160} required /></Field>
    <Field label="Updated announcement message"><textarea name="body" defaultValue={a.body} maxLength={4000} required /></Field>
    {!a.published && <>
      <AnnouncementFloorField buildingId={a.buildingId} label="Updated floor audience" floorId={a.floorId ?? undefined} />
      <Field label="Updated role audience" errorKey="targetRole"><select name="role" defaultValue={a.targetRole || ''}><option value="">All roles</option>
        {['Resident', 'Technician', 'BuildingManager'].map(r => <option key={r}>{r}</option>)}</select></Field>
      <Field label="Updated publish time" errorKey="publishAt"><input name="publish" type="datetime-local" defaultValue={localTime(a.publishAt)} required /></Field>
    </>}
    <Field label="Updated expiry time" errorKey="expiresAt"><input name="expires" type="datetime-local" defaultValue={localTime(a.expiresAt)} required /></Field>
    <p>Published audiences cannot be changed. Withdraw and recreate a notice to change its audience.</p>
  </ActionForm>
    <VersionedRemoval api={api} path={`/announcements/${a.id}`} version={a.version} title={`Withdraw announcement ${a.title}`}
      explanation="The notice will disappear for its audience and will not be republished. Its history is retained."
      onSuccess={refresh} submit="Withdraw" />
  </>;
}

function AnnouncementFloorField({ buildingId, label, floorId = '' }: { buildingId: string; label: string; floorId?: string }) {
  const { api, revision } = useApplication();
  const map = useLoad(() => read(api, `/buildings/${buildingId}/map`), [api, buildingId, revision]);
  const floors = map.data?.floors;
  return <>
    <ErrorMessage error={map.error} />
    {map.loading && <p role="status">Loading floors for the announcement audience...</p>}
    {floors?.length === 0 && <p>No floors configured. This announcement can target the entire building.</p>}
    <Field label={label} errorKey="floorId"><select name="floor" defaultValue={floorId}>
      <option value="">Entire building</option>
      {floorId && !floors?.some(floor => floor.id === floorId) && <option value={floorId}>Current floor</option>}
      {floors?.map(floor => <option key={floor.id} value={floor.id}>{floor.name}</option>)}
    </select></Field>
  </>;
}

export function NotificationsPage() {
  const { api, buildingId, revision, unreadCount, refresh } = useApplication();
  const [error, setError] = useState<unknown>();
  const [updating, startUpdate] = useTransition();
  const writeInFlight = useRef(false);
  type ReadChange = { id: string; read: boolean };
  const [pendingRead, showPendingRead] = useOptimistic<ReadChange | null, ReadChange>(null, (_, change) => change);

  function updateRead(change?: ReadChange) {
    if (writeInFlight.current || updating) return;
    writeInFlight.current = true;
    setError(undefined);
    startUpdate(async () => {
      try {
        if (change) {
          showPendingRead(change);
          await post(api, `/notifications/${encodeURIComponent(change.id)}/${change.read ? 'read' : 'unread'}`);
        } else {
          await post(api, '/notifications/read-all');
        }
        refresh();
      } catch (reason) {
        setError(reason);
      } finally {
        writeInFlight.current = false;
      }
    });
  }
  return <><h1>Notifications</h1><button disabled={updating} onClick={refresh}>Refresh inbox</button>
    <button disabled={updating || unreadCount === 0} onClick={() => updateRead()}>Mark all as read</button>
    {updating && <p role="status">Saving notification changes...</p>}
    <ErrorMessage error={error} />
    <Collection api={api} revision={revision} path="/notifications">
      {n => {
        const read = pendingRead?.id === n.id ? pendingRead.read : n.read;
        return <article className={`card ${read ? '' : 'unread'}`}><h2>{n.kind.replaceAll('.', ' ')}</h2><p>{date(n.at)}</p>
          {n.kind.startsWith('work_order.') && <Link href={workOrdersHref(buildingId, n.resourceId)}>Open repair</Link>}
          {n.kind.startsWith('statement.') && <Link href={workspaceUrl('/billing', buildingId)}>View statements</Link>}
          {n.kind === 'lease.expiring' && <Link href={workspaceUrl('/residents', undefined, undefined, n.resourceId)}>View lease</Link>}
          {n.kind === 'announcement.published' && <Link href={workspaceUrl('/announcements', buildingId)}>View announcement</Link>}
          {n.kind === 'meter.reading_recorded' && <Link href={workspaceUrl('/billing', buildingId)}>Review meter readings</Link>}
          <p><small>Record: {n.resourceId}</small></p>
          <button disabled={updating} onClick={() => updateRead({ id: n.id, read: !read })}>
            Mark as {read ? 'unread' : 'read'}
          </button></article>;
      }}
    </Collection></>;
}

export function AdministrationPage() {
  const { profile } = useApplication();
  const [selectedId, setSelectedId] = useState('');
  const [mode, setMode] = useState<'view' | 'edit'>('view');
  const [creating, setCreating] = useState(false);
  const [creatingPending, setCreatingPending] = useOptimistic(false);
  const addContact = useRef<HTMLButtonElement>(null);
  const opener = useRef<HTMLButtonElement>(null);
  if (!permits(profile, 'Administrator')) return <p>Administrator access is required.</p>;
  function openContact(id: string, button: HTMLButtonElement, mode: 'view' | 'edit') {
    opener.current = button;
    setCreating(false);
    setMode(mode);
    setSelectedId(id);
  }
  return <><h1>People & access</h1>
    <p>Find a contact, then open their details to manage contact information and access. People can belong to both groups.</p>
    <button ref={addContact} className="primary" onClick={event => {
      opener.current = event.currentTarget; setSelectedId(''); setCreating(true);
    }}>Add a contact</button>
    <div className="contact-directory">
      <ContactGroup group="management" title="Management" onOpen={openContact} />
      <ContactGroup group="residents" title="Residents" onOpen={openContact} />
    </div>
    {creating && <ContactDialog title="Add a contact" closeLabel="Cancel contact creation" opener={opener} fallback={addContact} busy={creatingPending}
      onClose={() => setCreating(false)}>
      <ContactCreation onPendingChange={setCreatingPending} onCreated={id => { setCreating(false); setMode('view'); setSelectedId(id); }} />
    </ContactDialog>}
    {selectedId && <ContactDetails key={selectedId} id={selectedId} initialMode={mode} opener={opener} fallback={addContact}
      onClose={() => setSelectedId('')} />}
  </>;
}

function ContactDialog({ title, closeLabel, opener, fallback, onClose, children, busy = false }: {
  title: string; closeLabel: string; opener: React.RefObject<HTMLButtonElement | null>;
  fallback: React.RefObject<HTMLButtonElement | null>; onClose: () => void; children: React.ReactNode; busy?: boolean;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  const titleId = useId();
  useEffect(() => {
    const element = dialog.current;
    if (!element) return;
    const overflow = document.body.style.overflow;
    const trigger = opener.current;
    const fallbackTrigger = fallback.current;
    element.showModal(); heading.current?.focus();
    document.body.style.overflow = 'hidden';
    return () => {
      element.close();
      document.body.style.overflow = overflow;
      (trigger?.isConnected && !trigger.disabled ? trigger : fallbackTrigger)?.focus();
    };
  }, [opener, fallback]);
  return <dialog ref={dialog} className="contact-dialog" aria-labelledby={titleId}
    onCancel={event => { event.preventDefault(); if (!busy) onClose(); }}
    onKeyDown={event => {
      if (event.key !== 'Tab') return;
      const controls = Array.from(event.currentTarget.querySelectorAll<HTMLElement>(
        'button, input, select, textarea, a[href], summary, [tabindex]',
      )).filter(control => control.tabIndex >= 0 && !control.matches(':disabled') && control.getClientRects().length > 0);
      const first = controls[0]; const last = controls.at(-1);
      if (!first) { event.preventDefault(); heading.current?.focus(); }
      else if (event.shiftKey && (document.activeElement === first || document.activeElement === heading.current)) {
        event.preventDefault(); last?.focus();
      } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault(); first.focus();
      }
    }}>
    <div className="section-heading"><h2 ref={heading} id={titleId} tabIndex={-1}>{title}</h2>
      <button type="button" disabled={busy} onClick={onClose}>{closeLabel}</button></div>
    {children}
  </dialog>;
}

function ContactCreation({ onCreated, onPendingChange }: {
  onCreated: (id: string) => void; onPendingChange: (pending: boolean) => void;
}) {
  const { api, refresh } = useApplication();
  const active = useRef(true);
  useEffect(() => {
    active.current = true;
    return () => { active.current = false; };
  }, []);
  return <ActionForm title="Create person" submit="Create contact" onSubmit={async f => {
    onPendingChange(true);
    try {
      return await post(api, '/people', {
        displayName: text(f, 'name'), email: text(f, 'email'), phone: text(f, 'phone'),
      });
    } finally { onPendingChange(false); }
  }} onSuccess={value => {
    refresh();
    if (active.current) onCreated(value.id);
  }}>
    <Field label="Display name" errorKey="displayName"><input name="name" required maxLength={120} /></Field>
    <PersonContactFields />
  </ActionForm>;
}

function ContactGroup({ group, title, onOpen }: {
  group: 'management' | 'residents'; title: string;
  onOpen: (id: string, button: HTMLButtonElement, mode: 'view' | 'edit') => void;
}) {
  const { api, revision } = useApplication();
  const [query, setQuery] = useState('');
  const [search, setSearch] = useState('');
  const [attempt, setAttempt] = useState(0);
  const [choice, setChoice] = useState('');
  const [sort, setSort] = useState('name');
  const [pageSize, setPageSize] = useState(25);
  const [page, setPage] = useState(1);
  const [account, setAccount] = useState(() => api);
  if (account !== api) {
    setAccount(() => api); setPage(1); setChoice(''); setSearch(''); setQuery(''); setSort('name'); setPageSize(25);
  }
  const results = useLoad(() => readPage(api, `/people?group=${group}&q=${encodeURIComponent(search)}&sort=${sort}`, page, pageSize),
    [api, group, search, sort, page, pageSize, revision, attempt]);
  const lastPage = results.data && Math.max(1, Math.ceil(results.data.total / pageSize));
  if (lastPage && page > lastPage) { setPage(lastPage); setChoice(''); }
  const person = results.data?.items.find(person => person.id === choice);
  if (results.data && choice && !person) setChoice('');
  const unavailable = results.loading || !!results.error || !person;
  return <section className="card" aria-labelledby={`${group}-contacts-title`}>
    <h2 id={`${group}-contacts-title`}>{title}</h2>
    <form className="contact-search" aria-label={`Search ${title.toLowerCase()}`} onSubmit={event => {
      event.preventDefault(); setChoice(''); setPage(1); setSearch(query.trim()); setAttempt(value => value + 1);
    }}>
      <Field label={`Search ${title.toLowerCase()} contacts`}><input type="search" value={query} maxLength={254}
        placeholder="Name, email, phone or username" onChange={event => setQuery(event.target.value)} /></Field>
      <button type="submit">Search</button>{search && <button type="button" onClick={() => {
        setChoice(''); setPage(1); setQuery(''); setSearch('');
      }}>Clear search</button>}
    </form>
    <Field label={`Sort ${title.toLowerCase()} contacts`}><select value={sort} onChange={event => {
      setSort(event.target.value); setPage(1); setChoice('');
    }}><option value="name">Name</option><option value="name-desc">Name descending</option><option value="email">Email</option></select></Field>
    <Field label={`Contacts per page for ${title.toLowerCase()}`}><select value={pageSize} onChange={event => {
      setPageSize(Number(event.target.value)); setPage(1); setChoice('');
    }}>{[25, 50, 100].map(size => <option key={size} value={size}>{size}</option>)}</select></Field>
    <p className="muted">{group === 'management'
      ? 'Administrators, building managers, technicians and recorded owners.'
      : 'Residents, household members and contacts awaiting access setup.'}</p>
    <ErrorMessage error={results.error} />
    {!!results.error && <button onClick={() => setAttempt(value => value + 1)}>Retry {title.toLowerCase()} contacts</button>}
    {results.loading && <p role="status">Loading {title.toLowerCase()} contacts...</p>}
    <div className="contact-selection">
      <Field label={`Select ${title.toLowerCase()} contact`}><select value={person?.id || ''}
        disabled={results.loading || !!results.error || !results.data?.items.length}
        onChange={event => setChoice(event.target.value)}>
        <option value="">Choose a contact</option>
        {results.data?.items.map(person => <option key={person.id} value={person.id}>
          {person.displayName} · {person.email}{person.isOwner ? ' · Recorded owner' :
            group === 'residents' && !person.isResident ? ' · Unassigned contact' : ''}
        </option>)}
      </select></Field>
      <div className="contact-actions" role="group" aria-label={`${title} contact actions`}>
        <button disabled={unavailable} onClick={event => { if (person) onOpen(person.id, event.currentTarget, 'view'); }}>View</button>
        <button disabled={unavailable} onClick={event => { if (person) onOpen(person.id, event.currentTarget, 'edit'); }}>Edit</button>
      </div>
    </div>
    {results.data && <>
      {results.data.items.length === 0 && <p className="empty">{search ? 'No matching contacts.' : 'No contacts in this group.'}</p>}
      <p className="muted">{results.data.total} {results.data.total === 1 ? 'contact' : 'contacts'}</p>
    </>}
    <div className="pager" role="group" aria-label={`${title} contact pages`}>
      <button disabled={results.loading || !results.data || page <= 1} onClick={() => { setChoice(''); setPage(page - 1); }}>Previous</button>
      <span>Page {page}{lastPage ? ` of ${lastPage}` : ''}</span>
      <button disabled={results.loading || !results.data || page >= (lastPage ?? 1)} onClick={() => { setChoice(''); setPage(page + 1); }}>Next</button>
    </div>
  </section>;
}

function ContactDetails({ id, initialMode, onClose, opener, fallback }: {
  id: string; initialMode: 'view' | 'edit'; onClose: () => void; opener: React.RefObject<HTMLButtonElement | null>;
  fallback: React.RefObject<HTMLButtonElement | null>;
}) {
  const { api, profile, buildings, revision, refresh } = useApplication();
  const contact = useLoad(() => read(api, `/people/${id}`), [api, id, revision], true);
  const [action, setAction] = useState<'contact' | 'roles' | 'local' | 'entra' | undefined>(initialMode === 'edit' ? 'contact' : undefined);
  const [changing, setChanging] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [savingContact, setSavingContact] = useOptimistic(false);
  const deleteInFlight = useRef(false);
  const [error, setError] = useState<unknown>();
  const [message, setMessage] = useState('');
  const rolesButton = useRef<HTMLButtonElement>(null);
  const person = contact.data;
  async function deleteContact(person: ReadResult<`/people/${string}`>) {
    if (deleteInFlight.current || savingContact || person.id === profile.personId) return;
    if (!window.confirm(`Delete ${person.displayName}? This removes the contact from active contact lists, disables their login and signs them out. Existing ownership, household, repair and financial history is kept. This cannot be undone here.`)) return;
    deleteInFlight.current = true;
    setDeleting(true); setError(undefined);
    try {
      await remove(api, `/people/${person.id}`, { version: person.version });
      onClose(); refresh();
    } catch (reason) { setError(reason); }
    finally { deleteInFlight.current = false; setDeleting(false); }
  }
  async function changeStatus(person: ReadResult<`/people/${string}`>) {
    const account = person.account;
    if (!account || changing) return;
    if (account.enabled && !window.confirm(`Disable ${person.displayName}'s account? This blocks application access without deleting their roles or records.`)) return;
    setChanging(true); setError(undefined); setMessage('');
    try {
      await put(api, `/accounts/${account.id}/status`, { enabled: !account.enabled, version: account.version });
      setMessage(`${person.displayName}'s account is now ${account.enabled ? 'disabled' : 'enabled'}.`); refresh();
    } catch (reason) { setError(reason); }
    finally { setChanging(false); }
  }
  return <ContactDialog title={person?.displayName || 'Contact details'} closeLabel="Close contact"
    opener={opener} fallback={fallback} onClose={onClose} busy={deleting || savingContact}>
    <section className="contact-details" aria-label="Selected contact" aria-busy={contact.loading}>
    {contact.loading && <p role="status">Loading contact details...</p>}
    <ErrorMessage error={contact.error || error} />
    <button disabled={contact.loading || changing || deleting || savingContact} onClick={refresh}>Refresh contact</button>
    {message && <p className="notice success" role="status">{message}</p>}
    {person && <>
      {action !== 'contact' && <>
      <dl><dt>Email</dt><dd>{person.email}</dd><dt>Phone</dt><dd>{person.phone}</dd>
        <dt>Login</dt><dd>{person.account ? `${person.account.userName || 'Microsoft sign-in'} · ${person.account.enabled ? 'Enabled' : 'Disabled'}` : 'No login account'}</dd></dl>
      {person.isOwner && <p>Recorded property/unit owner. Ownership does not grant application access; manage ownership dates in Residents & leases.</p>}
      <button disabled={contact.loading} onClick={() => { setAction('contact'); setMessage(''); }}>
        Edit contact details for {person.displayName}</button>
      {person.account ? <>
        <button ref={rolesButton} disabled={contact.loading} aria-label={`Manage roles for ${person.displayName}`} onClick={() => setAction('roles')}>Manage roles</button>
        <button disabled={contact.loading || changing || person.account.id === profile.id}
          aria-label={`${person.account.enabled ? 'Disable' : 'Enable'} account for ${person.displayName}`}
          onClick={() => changeStatus(person)}>{changing ? 'Saving...' : person.account.enabled ? 'Disable account' : 'Enable account'}</button>
        {person.account.id === profile.id && <small>You cannot disable your own account.</small>}
      </> : <>
        <p>Contact details do not grant access. Create a login before assigning roles.</p>
        {profile.localAccountsEnabled && <button disabled={contact.loading} onClick={() => setAction('local')}>Create local login</button>}
        <button disabled={contact.loading} onClick={() => setAction('entra')}>Connect Entra account</button>
      </>}
      </>}
      {action === 'contact' && <><fieldset disabled={deleting}><PersonEditor person={person} path={`/people/${person.id}`} onPendingChange={setSavingContact} onSaved={() => {
        setAction(undefined); setMessage('Contact details saved.');
      }} /><button disabled={savingContact} onClick={() => setAction(undefined)}>Cancel contact changes</button>
      <button type="button" className="danger" disabled={contact.loading || savingContact || person.id === profile.personId}
        onClick={() => deleteContact(person)}>Delete contact</button>
      {person.id === profile.personId && <p>You cannot delete your own administrator contact.</p>}
      </fieldset>{deleting && <p role="status">Deleting contact...</p>}</>}
      {action === 'roles' && person.account && <RoleEditor account={person.account} name={person.displayName}
        buildings={buildings} onClose={() => { setAction(undefined); rolesButton.current?.focus(); }} />}
      {!person.account && action === 'local' && profile.localAccountsEnabled && <ActionForm title="Create local login" submit="Create login"
        onSuccess={() => { setAction(undefined); refresh(); }} onSubmit={f => post(api, '/accounts/local', {
          personId: person.id, userName: text(f, 'username'), password: text(f, 'password'),
        })}><p>Development only. Login will be created for {person.displayName}; existing passwords are never overwritten.</p>
        <LocalLoginFields />
      </ActionForm>}
      {!person.account && action === 'entra' && <ActionForm title="Connect Entra account" onSuccess={() => { setAction(undefined); refresh(); }}
        onSubmit={f => post(api, '/accounts', { personId: person.id, objectId: text(f, 'object') })}>
        <p>Connect Microsoft sign-in for {person.displayName}. This does not assign roles.</p>
        <Field label="Entra user object ID (not the app client ID)" errorKey="objectId"><input name="object" required /></Field>
      </ActionForm>}
      {!person.account && (action === 'local' || action === 'entra') &&
        <button onClick={() => setAction(undefined)}>Cancel account setup</button>}
    </>}
    </section>
  </ContactDialog>;
}

function PersonContactFields({ email = '', phone = '' }: { email?: string; phone?: string }) {
  return <><Field label="Email"><input name="email" type="email" required maxLength={254} defaultValue={email} /></Field>
    <Field label="Phone"><input name="phone" type="tel" required maxLength={50} defaultValue={phone} /></Field></>;
}

function PersonEditor({ person, path, onSaved, onPendingChange }: {
  person: { id: string; displayName: string; email: string; phone: string; version: string };
  path: `/people/${string}` | `/buildings/${string}/people/${string}`;
  onSaved?: () => void;
  onPendingChange?: (pending: boolean) => void;
}) {
  const { api, refresh } = useApplication();
  return <ActionForm key={`${person.id}:${person.version}`} title={`Update contact details for ${person.displayName}`}
    onSuccess={() => { refresh(); onSaved?.(); }} onSubmit={async f => {
      onPendingChange?.(true);
      try {
        return await put(api, path, {
          displayName: text(f, 'displayName'), email: text(f, 'email'), phone: text(f, 'phone'), version: person.version,
        });
      } finally { onPendingChange?.(false); }
    }}>
    <Field label="Updated display name" errorKey="displayName"><input name="displayName" required maxLength={120} defaultValue={person.displayName} /></Field>
    <PersonContactFields email={person.email} phone={person.phone} />
  </ActionForm>;
}

function LocalLoginFields() {
  return <><Field label="New username"><input name="username" required maxLength={64} pattern="[a-zA-Z0-9._-]+" autoComplete="off" /></Field>
    <Field label="New password"><input name="password" type="password" required minLength={8} maxLength={128} autoComplete="new-password" /></Field></>;
}

function RoleEditor({ account, name, buildings, onClose }: {
  account: Pick<Account, 'id' | 'enabled' | 'version'>; name: string; buildings: { id: string; name: string }[]; onClose: () => void;
}) {
  const { api, profile, revision, refresh } = useApplication();
  const [role, setRole] = useState<Role>('Resident');
  const [failure, setFailure] = useState<unknown>();
  const [revoking, setRevoking] = useState(false);
  const [editing, setEditing] = useState<string>();
  const [saved, setSaved] = useState(false);
  const grants = useLoad(() => read(api, `/accounts/${account.id}/roles`), [api, account.id, revision]);
  const roleName = (value: Role) => value === 'BuildingManager' ? 'Building manager' : value;
  return <section aria-labelledby="role-editor-title">
    <div className="section-heading"><h2 id="role-editor-title">Manage roles for {name}</h2>
      <button type="button" onClick={onClose}>Close roles</button></div>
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
            try { await remove(api, `/accounts/${account.id}/roles/${grant.id}`); refresh(); }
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
      onSubmit={f => post(api, `/accounts/${account.id}/roles`, {
        role, buildingId: role === 'Administrator' ? null : text(f, 'building'),
      })}>
      <Field label="Role"><select name="role" value={role} onChange={e => setRole(e.target.value as Role)}>
        {(['Resident', 'Technician', 'BuildingManager', 'Administrator'] as const).map(r =>
          <option key={r} value={r}>{roleName(r)}</option>)}</select></Field>
      {role !== 'Administrator' && <Field label="Building" errorKey="buildingId"><select name="building" required><option value="">Choose building</option>
        {buildings.map(b => <option key={b.id} value={b.id}>{b.name}</option>)}</select></Field>}
    </ActionForm> : <p>This account is disabled. New roles cannot be granted.</p>}
  </section>;
}

function RoleAssignmentEditor({ account, grant, buildings, onSaved, onCancel }: {
  account: Pick<Account, 'id' | 'enabled' | 'version'>; grant: RoleGrant; buildings: { id: string; name: string }[]; onSaved: () => void; onCancel: () => void;
}) {
  const { api } = useApplication();
  const [role, setRole] = useState<Role>(grant.role);
  return <ActionForm title="Edit assigned role" submit="Save changes" onSuccess={onSaved} onSubmit={f => {
    if (!grant.version) throw new Error('Refresh the assigned roles before saving this change.');
    return put(api, `/accounts/${account.id}/roles/${grant.id}`, {
      role, buildingId: role === 'Administrator' ? null : text(f, 'building'), version: grant.version,
    });
  }}>
    <Field label="Assigned role"><select name="role" value={role} onChange={e => setRole(e.target.value as Role)}>
      {(['Resident', 'Technician', 'BuildingManager', 'Administrator'] as const).map(value => <option key={value} value={value}>
        {value === 'BuildingManager' ? 'Building manager' : value}</option>)}
    </select></Field>
    {role !== 'Administrator' && <Field label="Assigned building" errorKey="buildingId"><select name="building" defaultValue={grant.buildingId || ''} required>
      <option value="">Choose building</option>{buildings.map(building => <option key={building.id} value={building.id}>{building.name}</option>)}
    </select></Field>}
    <button type="button" onClick={onCancel}>Cancel changes</button>
  </ActionForm>;
}

export { AuditPage } from './audit';

export function SettingsPage() {
  const { api, profile, revision, refresh } = useApplication();
  const admin = permits(profile, 'Administrator');
  const reader = readsBuilding(profile);
  const [policyAttempt, setPolicyAttempt] = useState(0);
  const [catalogAttempt, setCatalogAttempt] = useState(0);
  const policies = useLoad(() => reader ? read(api, '/settings/sla') : Promise.resolve([]), [api, reader, revision, policyAttempt]);
  const catalog = useLoad(() => reader ? read(api, '/settings/catalog') : Promise.resolve([]), [api, reader, revision, catalogAttempt]);
  if (!reader) return <p>Administrator or building manager access is required.</p>;
  return <><h1>Service-level settings</h1><p>Elapsed-hour deadlines apply to new work. Changing a policy does not silently rewrite existing deadlines.</p>
    <section aria-labelledby="sla-policies-title">
      <h2 id="sla-policies-title">{admin ? 'SLA policies' : 'SLA policies (read only)'}</h2>
      {policies.loading && <p role="status">Loading SLA policies...</p>}
      {!!policies.error && <>
        <ErrorMessage error={policies.error} />
        <button onClick={() => setPolicyAttempt(attempt => attempt + 1)}>Retry SLA policies</button>
      </>}
      {policies.data?.length === 0 && <p className="empty">No SLA policies configured.</p>}
      {!!policies.data?.length && (admin ? <div className="form-grid">{policies.data.map(s => <ActionForm key={s.priority}
        title={`${s.priority} priority`} onSuccess={refresh} onSubmit={f => put(api, `/settings/sla/${s.priority}`, {
          hours: number(f, 'hours'), autoCloseHours: number(f, 'auto'),
        })}>
        <Field label="Resolution deadline (hours)"><input name="hours" type="number" min="1" max="8760" required defaultValue={s.hours} /></Field>
        <Field label="Auto-close after resolution (hours)" errorKey="autoCloseHours"><input name="auto" type="number" min="1" max="8760" required defaultValue={s.autoCloseHours} /></Field>
        <p>Repairs remain open for at least seven days after resolution so residents can reopen them, even if a shorter auto-close period is configured.</p>
      </ActionForm>)}</div> : <div className="card">{policies.data.map(s =>
        <p key={s.priority}>{s.priority}: {s.hours} hours; auto-close after {s.autoCloseHours} hours.</p>)}</div>)}
    </section>
    <section className="card" aria-labelledby="settings-catalog-title">
      <h2 id="settings-catalog-title">Categories and utility types</h2>
      {catalog.loading && <p role="status">Loading categories and utility types...</p>}
      {!!catalog.error && <>
        <ErrorMessage error={catalog.error} />
        <button onClick={() => setCatalogAttempt(attempt => attempt + 1)}>Retry categories and utility types</button>
      </>}
      {catalog.data?.length === 0 && <p className="empty">No categories or utility types configured.</p>}
      {catalog.data?.map(c => <p key={c.id}>
        {c.kind}: {c.name} ({c.enabled ? 'Enabled' : 'Disabled'})
        {admin && <CatalogToggle entry={c} />}
      </p>)}
    </section>
    {admin && <ActionForm title="Add category or utility type" onSuccess={refresh} onSubmit={async f => {
      const kind = text(f, 'kind');
      if (kind !== 'Category' && kind !== 'UtilityType') throw new Error('Select a valid configuration type.');
      return post(api, '/settings/catalog', { kind, name: text(f, 'name'), enabled: true });
    }}>
      <Field label="Configuration type"><select name="kind"><option value="Category">Maintenance category</option><option value="UtilityType">Utility type</option></select></Field>
      <Field label="Configuration name"><input name="name" required maxLength={30} /></Field>
    </ActionForm>}
  </>;
}

function CatalogToggle({ entry }: { entry: CatalogEntry }) {
  const { api, refresh } = useApplication();
  const [error, setError] = useState<unknown>();
  return <><button onClick={async () => {
    try { await put(api, `/settings/catalog/${entry.id}`, { kind: entry.kind, name: entry.name, enabled: !entry.enabled }); refresh(); }
    catch (reason) { setError(reason); }
  }}>{entry.enabled ? 'Disable' : 'Enable'} {entry.name}</button><ErrorMessage error={error} /></>;
}
