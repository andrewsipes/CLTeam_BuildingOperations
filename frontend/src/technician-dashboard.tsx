import { post, read } from './workspace-api';
import React, { useState } from 'react';
import Link from 'next/link';
import { all, permits, useApplication } from './context';
import { Widget } from './dashboard-widgets';
import { actionLabel, availableTransitions, workStatusLabel } from './maintenance';
import { FloorMap } from './pages';
import { WorkOrder } from './types';
import { ActionForm, date, ErrorMessage, Field, useLoad } from './ui';
import { workspaceUrl } from './workspace-navigation';
import { workOrdersHref } from './work-order-navigation';

export function useTechnicianModules(enabled: boolean) {
  const { api, buildingId, profile, revision, refresh } = useApplication();
  const [filters, setFilters] = useState({
    deadlines: { all: false, today: true, overdue: true }, status: '', priority: '', search: '', page: 1,
  });
  const work = useLoad(() => enabled ? all(api, `/work-orders?buildingId=${buildingId}&sort=due`) : Promise.resolve(null),
    [api, buildingId, revision, profile, enabled]);
  const map = useLoad(() => enabled ? read(api, `/buildings/${buildingId}/map`) : Promise.resolve(null),
    [api, buildingId, revision, profile, enabled]);
  const pending = work.data?.filter(w => w.buildingId === buildingId && w.technicianId === profile.id &&
    permits(profile, 'Technician', w.buildingId) && !['Resolved', 'Closed', 'Cancelled'].includes(w.status)) || [];
  const now = new Date();
  const overdue = (w: WorkOrder) => new Date(w.dueAt) < now;
  const dueToday = (w: WorkOrder) => new Date(w.dueAt).toDateString() === now.toDateString();
  const filtered = pending.filter(w => (!filters.status || w.status === filters.status) &&
    (!filters.priority || w.priority === filters.priority) &&
    w.title.toLocaleLowerCase().includes(filters.search.trim().toLocaleLowerCase()) &&
    (filters.deadlines.all || (filters.deadlines.today && dueToday(w)) || (filters.deadlines.overdue && overdue(w))));
  const pages = Math.max(1, Math.ceil(filtered.length / 10));
  const page = Math.min(filters.page, pages);
  const visible = filtered.slice((page - 1) * 10, page * 10);
  function filter(key: 'status' | 'priority' | 'search', value: string) {
    setFilters(current => ({ ...current, [key]: value, page: 1 }));
  }
  function toggleDeadline(key: 'all' | 'today' | 'overdue') {
    setFilters(current => ({ ...current, page: 1, deadlines: key === 'all'
      ? { all: !current.deadlines.all, today: false, overdue: false }
      : { ...current.deadlines, all: false, [key]: !current.deadlines[key] } }));
  }
  if (!enabled) return null;
  return <>
    <Widget title="Assigned work" className="dashboard-queue">
      <ErrorMessage error={work.error} />
      {work.loading && <p role="status">Loading assigned work...</p>}
      {work.data && <>
        <div className="queue-deadline-filters" role="group" aria-label="Queue deadline filters">
          <button type="button" aria-pressed={filters.deadlines.all} onClick={() => toggleDeadline('all')}>
            Open ({pending.length})
          </button>
          <button type="button" aria-pressed={filters.deadlines.today} onClick={() => toggleDeadline('today')}>
            Due today ({pending.filter(dueToday).length})
          </button>
          <button type="button" aria-pressed={filters.deadlines.overdue} onClick={() => toggleDeadline('overdue')}>
            Overdue ({pending.filter(overdue).length})
          </button>
        </div>
        <div className="filters">
          <Field label="Search my queue"><input value={filters.search} onChange={e => filter('search', e.target.value)} /></Field>
          <Field label="Queue status"><select value={filters.status} onChange={e => filter('status', e.target.value)}>
            <option value="">All open statuses</option>
            {(['Submitted', 'Triaged', 'Assigned', 'InProgress', 'OnHold'] as const).map(s =>
              <option key={s} value={s}>{workStatusLabel(s)}</option>)}
          </select></Field>
          <Field label="Queue priority"><select value={filters.priority} onChange={e => filter('priority', e.target.value)}>
            <option value="">All priorities</option>
            {['Low', 'Normal', 'High', 'Urgent'].map(p => <option key={p}>{p}</option>)}
          </select></Field>
        </div>
        <p className="muted">Assigned to you in this building, earliest deadline first. Deadlines use your local time.
          {' '}Select Due today and Overdue together, or Open for the whole queue. Counts cover your whole open queue.
          {' '}Due today includes work already overdue today. Red means overdue; yellow means due today but not yet overdue.</p>
        {visible.length === 0 ? <p className="empty">No matching open work orders.</p> :
          <div className="table-scroll" tabIndex={0} role="region" aria-label="Assigned work table"><table><thead><tr>
            {['Request', 'Location', 'Status', 'Priority', 'Due', 'Actions'].map(c => <th key={c} scope="col">{c}</th>)}
          </tr></thead><tbody>{visible.map(w => {
            const unit = map.data?.units.find(u => u.id === w.unitId);
            const floor = map.data?.floors.find(f => f.id === unit?.floorId);
            const deadline = overdue(w) ? 'overdue' : dueToday(w) ? 'today' : null;
            return <tr key={w.id} className={deadline ? `queue-deadline-${deadline}` : undefined}>
              <td><Link href={workOrdersHref(buildingId, w.id)}>{w.title}</Link></td>
              <td>{unit ? `Unit ${unit.number}${floor ? ` · ${floor.name}` : ''}` :
                map.loading ? 'Loading location...' : 'Location unavailable'}</td>
              <td>{workStatusLabel(w.status)}</td><td>{w.priority}</td>
              <td>{date(w.dueAt)}{deadline && <strong className="queue-deadline-label">
                {deadline === 'overdue' ? 'Overdue' : 'Due today'}
              </strong>}</td>
              <td className="dashboard-actions">{availableTransitions(w, false, true, false).map(next =>
                <ActionForm key={`${w.version}-${next}`} title={`${actionLabel(w, next)}: ${w.title}`}
                  submit={actionLabel(w, next)} onSuccess={refresh} onSubmit={() =>
                    post(api, `/work-orders/${w.id}/transitions`, { status: next, version: w.version })}>{null}</ActionForm>)}
                <Link href={workOrdersHref(buildingId, w.id)}>Details, notes & photos</Link>
              </td>
            </tr>;
          })}</tbody></table></div>}
        {visible.length > 0 && <p className="muted">Scroll the table horizontally on smaller screens to see locations, deadlines, and actions.</p>}
        <div className="pager">
          <button disabled={page === 1} onClick={() => setFilters(current => ({ ...current, page: page - 1 }))}>Previous</button>
          <span>Page {page} of {pages} · {filtered.length} matching work orders</span>
          <button disabled={page === pages} onClick={() => setFilters(current => ({ ...current, page: page + 1 }))}>Next</button>
        </div>
      </>}
    </Widget>
    <Widget title="Assigned work by floor">
      <ErrorMessage error={map.error} />
      {map.loading && <p role="status">Loading floor map...</p>}
      {map.data && work.loading && <p role="status">Loading assignments for the floor map...</p>}
      {map.data && work.data && <FloorMap embedded map={{ ...map.data, occupiedUnitIds: null,
        openWorkOrderUnitIds: pending.map(w => w.unitId),
        unitStatuses: map.data.unitStatuses.map(status => ({ ...status, occupancy: null,
          operationalState: status.operationalState === 'Unavailable' ? 'Unavailable' :
            pending.some(w => w.unitId === status.unitId && w.status === 'InProgress') ? 'UnderMaintenance' :
              pending.some(w => w.unitId === status.unitId) ? 'OpenIssue' : 'Normal' })) }} />}
      <p className="muted">Open issue and Under maintenance highlight your open assignments, regardless of queue filters.
        Unavailable takes priority. Read-only; no occupancy data shown.</p>
      {work.error ? <p>Assigned locations cannot be highlighted until the queue is available.</p> : null}
      <Link href={workspaceUrl('/map', buildingId)}>Open floor map</Link>
    </Widget>
  </>;
}
