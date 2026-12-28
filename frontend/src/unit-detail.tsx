import React, { useEffect, useId, useRef, useState } from 'react';
import Link from 'next/link';
import { readsBuilding, useApplication } from './context';
import { BuildingMap, Unit } from './types';
import { operationLabel } from './floor-map-legend';
import { workspaceUrl } from './workspace-navigation';
import { RouteStatus } from './route-status';
import { ApiError } from './api';
import { read } from './workspace-api';
import { Collection, date, ErrorMessage, Field, useLoad } from './ui';
import { workOrdersHref } from './work-order-navigation';
import { unitHref } from './unit-navigation';

export function UnitDetail({ id }: { id: string }) {
  const { api, buildingId, profile, revision } = useApplication();
  const [attempt, setAttempt] = useState(0);
  const path = `/buildings/${buildingId}/units/${id}` as const;
  const result = useLoad(() => buildingId ? read(api, path) : Promise.resolve(null),
    [api, buildingId, id, revision, attempt]);
  const unit = result.data;
  if (!buildingId) return <p>Select a building to view unit details.</p>;
  if (result.loading) return <p role="status">Loading unit details...</p>;
  if (result.error instanceof ApiError && (result.error.status === 403 || result.error.status === 404))
    return <><RouteStatus status={result.error.status} /><Link href={workspaceUrl('/map', buildingId)}>Back to floor map</Link></>;
  if (result.error) return <><ErrorMessage error={result.error} />
    <button onClick={() => setAttempt(value => value + 1)}>Retry unit details</button></>;
  if (!unit) return null;
  const lease = unit.currentLease;
  return <>
    <section className="card">
      <h1>{unit.isCommonSpace ? 'Common area' : 'Unit'} {unit.number}</h1>
      {unit.archived && <p className="notice">Archived unit. Retained records are read-only; new work cannot be added.</p>}
      <dl className="unit-details">
        <dt>Building</dt><dd>{unit.buildingName}</dd>
        <dt>Floor</dt><dd>{unit.floorName}</dd>
        <dt>Area (m²)</dt><dd>{unit.area}</dd>
        <dt>Type</dt><dd>{unit.isCommonSpace ? 'Common area' : unit.type ?? 'Not recorded'}</dd>
        <dt>Rooms</dt><dd>{unit.isCommonSpace ? 'Not applicable' : unit.rooms ?? 'Not recorded'}</dd>
        <dt>Occupancy</dt><dd>{unit.isCommonSpace ? 'Not applicable' : unit.occupancy ?? 'Not shared'}</dd>
        <dt>Operation</dt><dd>{operationLabel(unit.operationalState)}</dd>
      </dl>
      <p>Repair states and records reflect work visible to your role.</p>
      <Link href={workspaceUrl('/map', buildingId)}>Back to floor map</Link>
    </section>
    <section className="card" aria-label="Current lease">
      <h2>Current lease</h2>
      {unit.isCommonSpace ? <p>Not applicable to a common area.</p> : !unit.permissions.lease ?
        <p>Lease details are restricted for this unit.</p> : lease ? <dl className="unit-details">
          <dt>From</dt><dd>{lease.from}</dd><dt>Until (exclusive)</dt><dd>{lease.until}</dd>
          <dt>Monthly rent</dt><dd>{lease.monthlyRent} {lease.currency ?? '(currency not recorded)'}</dd>
          <dt>Deposit</dt><dd>{lease.deposit == null ? 'Not recorded' : `${lease.deposit} ${lease.currency ?? ''}`}</dd>
        </dl> : <p>No current lease.</p>}
    </section>
    <section className="card" aria-label="Open work orders">
      <h2>Open work orders</h2>
      <Collection api={api} path={`${path}/work-orders`} revision={revision} pageSize={5}>
        {work => <article><h3><Link href={workOrdersHref(buildingId, work.id)}>{work.title}</Link></h3>
          <p>{work.status} · {work.priority} priority · Created {date(work.createdAt)} · Due {date(work.dueAt)}</p></article>}
      </Collection>
    </section>
    <section className="card" aria-label="Past work orders">
      <h2>Past work orders</h2><p>Resolved, closed and cancelled work visible to your role.</p>
      <Collection api={api} path={`${path}/work-orders?past=true`} revision={revision} pageSize={5}>
        {work => <article><h3><Link href={workOrdersHref(buildingId, work.id)}>{work.title}</Link></h3>
          <p>{work.status} · Created {date(work.createdAt)}</p></article>}
      </Collection>
    </section>
    <section className="card" aria-label="Meters and recent readings">
      <h2>Meters and recent readings</h2>
      {!unit.permissions.meters ? <p>Meter records are restricted for this unit.</p> :
        <Collection api={api} path={`${path}/meters`} revision={revision} pageSize={5}>
          {meter => <article><h3>{meter.serialNumber} · {meter.utility}</h3>
            {meter.retiredOn && <p>Retired {meter.retiredOn}</p>}
            <p>Up to five most recent readings; corrections are included.</p>
            {meter.recentReadings.length ? <ul>{meter.recentReadings.map(reading =>
              <li key={reading.id}>{reading.date}: {reading.value}{reading.corrected && ' (corrected)'}</li>)}</ul> : <p>No readings recorded.</p>}
            <MeterReadingHistory meterId={meter.id} />
          </article>}
        </Collection>}
    </section>
    <section className="card" aria-label="Recent statements">
      <h2>Recent statements</h2><p>Newest issued first, five per page. Amounts use recorded billing values.</p>
      {!unit.permissions.statements ? <p>Statement records are restricted for this unit.</p> :
        <Collection api={api} path={`${path}/statements`} revision={revision} pageSize={5}>
          {statement => <article><h3>{statement.from} – {statement.until}</h3>
            <p>Issued {date(statement.issuedAt)} · Due {statement.dueDate}</p>
            <dl className="unit-details"><dt>Total</dt><dd>{statement.total}</dd>
              <dt>Paid</dt><dd>{statement.paid}</dd><dt>Outstanding</dt><dd>{Math.max(0, statement.total - statement.paid).toFixed(2)}</dd>
              <dt>Overdue</dt><dd>{statement.overdue ? 'Yes' : 'No'}</dd></dl></article>}
        </Collection>}
    </section>
    <section className="card" aria-label="Unit history">
      <h2>Unit history</h2><p>Recorded lease, occupancy and ownership periods visible to your role. Repair history is above.</p>
      {!unit.permissions.history ? <p>Unit history is restricted for this unit.</p> :
        <Collection api={api} path={`${path}/history`} revision={revision} pageSize={5}>
          {record => <article><h3>{record.kind}{record.cancelled && ' (cancelled)'}</h3>
            <p>{record.from} – {record.until ?? 'Open ended'}{record.until && ' (end exclusive)'}</p></article>}
        </Collection>}
    </section>
    {readsBuilding(profile, buildingId) && <OccupancyHistory key={path} path={path} />}
  </>;
}

function OccupancyHistory({ path }: { path: `/buildings/${string}/units/${string}` }) {
  const { api, revision } = useApplication();
  const [dateInput, setDateInput] = useState('');
  const [lookup, setLookup] = useState({ date: '', submission: 0 });
  return <section className="card" aria-label="Occupancy history by date">
    <h2>Occupancy history by date</h2>
    <p>Look up recorded household occupants and owners on a date. Ownership does not indicate residence.</p>
    <form onSubmit={event => {
      event.preventDefault();
      setLookup(previous => ({ date: dateInput, submission: previous.submission + 1 }));
    }}>
      <Field label="Date to look up">
        <input type="date" name="on" required value={dateInput} onChange={event => setDateInput(event.target.value)} />
      </Field>
      <button type="submit">Look up date</button>
    </form>
    {lookup.date && <>
      <h3>Records on {lookup.date}</h3>
      <Collection key={lookup.submission} api={api} path={`${path}/occupancy-history?${new URLSearchParams({ on: lookup.date })}`}
        revision={revision} columns={['Person', 'Recorded capacity']} accessiblePaging>
        {person => <><td>{person.displayName}</td>
          <td>{[person.isOccupant ? 'Household occupant' : null, person.isOwner ? 'Owner' : null].filter(Boolean).join(', ')}</td></>}
      </Collection>
    </>}
  </section>;
}

function MeterReadingHistory({ meterId }: { meterId: string }) {
  const { api, revision } = useApplication();
  const [expanded, setExpanded] = useState(false);
  return <><button type="button" aria-expanded={expanded} onClick={() => setExpanded(value => !value)}>
    {expanded ? 'Hide reading history' : 'Show all reading history'}</button>
    {expanded && <Collection api={api} path={`/meters/${meterId}/readings`} revision={revision} pageSize={5}>
      {reading => <p>{reading.date}: {reading.value}{reading.correctionSequence > 0 && ' (corrected)'}</p>}
    </Collection>}
  </>;
}

function UnitDetailFields({ map, unit, buildingName }: { map: BuildingMap; unit: Unit; buildingName?: string }) {
  const status = map.unitStatuses.find(candidate => candidate.unitId === unit.id);
  return <>
    <dl className="unit-details">
      <dt>Building</dt><dd>{buildingName || 'Not recorded'}</dd>
      <dt>Floor</dt><dd>{map.floors.find(floor => floor.id === unit.floorId)?.name || 'Not recorded'}</dd>
      <dt>Area (m²)</dt><dd>{unit.area}</dd>
      <dt>Type</dt><dd>{unit.isCommonSpace ? 'Common area' : unit.type || 'Not recorded'}</dd>
      <dt>Rooms</dt><dd>{unit.isCommonSpace ? 'Not applicable' : unit.rooms ?? 'Not recorded'}</dd>
      <dt>Occupancy</dt><dd>{unit.isCommonSpace ? 'Not applicable' : status?.occupancy || 'Not shared'}</dd>
      <dt>Operation</dt><dd>{operationLabel(status?.operationalState)}</dd>
    </dl>
    <p>Repair states reflect work visible to your role.</p>
  </>;
}

export function UnitDetailDialog({ map, unit, buildingName, opener, fallback, onClose }: {
  map: BuildingMap; unit: Unit; buildingName?: string; onClose: () => void;
  opener: React.RefObject<HTMLElement | SVGElement | null>; fallback: React.RefObject<HTMLElement | null>;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  const closeButton = useRef<HTMLButtonElement>(null);
  const backdropPressed = useRef(false);
  const titleId = useId();
  useEffect(() => {
    const element = dialog.current!;
    const trigger = opener.current;
    const fallbackTrigger = fallback.current;
    const overflow = document.body.style.overflow;
    element.showModal();
    heading.current?.focus();
    document.body.style.overflow = 'hidden';
    return () => {
      element.close();
      document.body.style.overflow = overflow;
      (trigger?.isConnected ? trigger : fallbackTrigger)?.focus();
    };
  }, [opener, fallback]);
  function isBackdrop(event: React.MouseEvent<HTMLDialogElement>) {
    const bounds = event.currentTarget.getBoundingClientRect();
    return event.target === event.currentTarget &&
      (event.clientX < bounds.left || event.clientX > bounds.right || event.clientY < bounds.top || event.clientY > bounds.bottom);
  }
  return <dialog ref={dialog} className="contact-dialog unit-detail-dialog" aria-labelledby={titleId}
    onCancel={event => { event.preventDefault(); onClose(); }}
    onMouseDown={event => { backdropPressed.current = isBackdrop(event); }}
    onClick={event => { if (backdropPressed.current && isBackdrop(event)) onClose(); backdropPressed.current = false; }}
    onKeyDown={event => {
      if (event.key !== 'Tab') return;
      const controls = [...event.currentTarget.querySelectorAll<HTMLElement>('button, a[href]')];
      const index = controls.indexOf(document.activeElement as HTMLElement);
      event.preventDefault();
      controls[index < 0 ? (event.shiftKey ? controls.length - 1 : 0) :
        (index + (event.shiftKey ? -1 : 1) + controls.length) % controls.length]?.focus();
    }}>
    <div className="section-heading">
      <h2 ref={heading} id={titleId} tabIndex={-1}>{unit.isCommonSpace ? 'Common area' : 'Unit'} {unit.number}</h2>
      <button ref={closeButton} type="button" onClick={onClose} aria-label="Close unit details">Close</button>
    </div>
    <UnitDetailFields map={map} unit={unit} buildingName={buildingName} />
    <Link href={unitHref(unit.buildingId, unit.id)}>Open full unit details</Link>
  </dialog>;
}
