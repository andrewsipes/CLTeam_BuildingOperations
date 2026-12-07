import { post, read } from './workspace-api';
import React, { useState } from 'react';
import Link from 'next/link';
import { all, permits, useApplication } from './context';
import { Facts, Widget } from './dashboard-widgets';
import { actionLabel, availableTransitions, workStatusLabel } from './maintenance';
import { FloorMap } from './pages';
import { WorkOrder } from './types';
import { ActionForm, date, ErrorMessage, Field, useLoad } from './ui';
import { workspaceUrl } from './workspace-navigation';
import { workOrdersHref } from './work-order-navigation';

export function TechnicianDashboard() {
  const { api, buildingId, profile, revision, refresh } = useApplication();
  const [filters, setFilters] = useState({ deadline: 'all', status: '', priority: '', search: '', page: 1 });
  const work = useLoad(() => all(api, `/work-orders?buildingId=${buildingId}&sort=due`),
    [api, buildingId, revision, profile]);
  const map = useLoad(() => read(api, `/buildings/${buildingId}/map`), [api, buildingId, revision, profile]);
  const pending = work.data?.filter(w => w.buildingId === buildingId && w.technicianId === profile.id &&
    permits(profile, 'Technician', w.buildingId) && !['Resolved', 'Closed', 'Cancelled'].includes(w.status)) || [];
  const now = new Date();
  const overdue = (w: WorkOrder) => new Date(w.dueAt) < now;
  const dueToday = (w: WorkOrder) => new Date(w.dueAt).toDateString() === now.toDateString();
  const filtered = pending.filter(w => (!filters.status || w.status === filters.status) &&
    (!filters.priority || w.priority === filters.priority) &&
    w.title.toLocaleLowerCase().includes(filters.search.trim().toLocaleLowerCase()) &&
    (filters.deadline === 'all' || (filters.deadline === 'today' ? dueToday(w) : overdue(w))));
  const pages = Math.max(1, Math.ceil(filtered.length / 10));
  const page = Math.min(filters.page, pages);
  const visible = filtered.slice((page - 1) * 10, page * 10);
  function filter(key: 'deadline' | 'status' | 'priority' | 'search', value: string) {
    setFilters(current => ({ ...current, [key]: value, page: 1 }));
  }
  return <>
    <Widget title="Assigned work" className="dashboard-queue">
      <ErrorMessage error={work.error} />
      {work.loading && <p role="status">Loading assigned work...</p>}
      {work.data && <>
        <Facts values={[[ 'Open', pending.length ], ['Due today', pending.filter(dueToday).length],
          ['Overdue', pending.filter(overdue).length]]} />
        <div className="filters">
          <Field label="Search my queue"><input value={filters.search} onChange={e => filter('search', e.target.value)} /></Field>
          <Field label="Queue filter"><select value={filters.deadline} onChange={e => filter('deadline', e.target.value)}>
            <option value="all">All assigned ({pending.length})</option>
            <option value="today">Due today ({pending.filter(dueToday).length})</option>
            <option value="overdue">Overdue ({pending.filter(overdue).length})</option>
          </select></Field>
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
          {' '}Due today includes work already overdue today. Counts cover your whole open queue.</p>
        {visible.length === 0 ? <p className="empty">No matching open work orders.</p> :
          <div className="table-scroll"><table><thead><tr>
            {['Request', 'Location', 'Status', 'Priority', 'Due', 'Actions'].map(c => <th key={c} scope="col">{c}</th>)}
          </tr></thead><tbody>{visible.map(w => {
            const unit = map.data?.units.find(u => u.id === w.unitId);
            const floor = map.data?.floors.find(f => f.id === unit?.floorId);
            return <tr key={w.id}>
              <td><Link href={workOrdersHref(buildingId, w.id)}>{w.title}</Link></td>
              <td>{unit ? `Unit ${unit.number}${floor ? ` · ${floor.name}` : ''}` :
                map.loading ? 'Loading location...' : 'Location unavailable'}</td>
              <td>{workStatusLabel(w.status)}</td><td>{w.priority}</td>
              <td>{date(w.dueAt)}{overdue(w) && ' · Overdue'}</td>
              <td className="dashboard-actions">{availableTransitions(w, false, true, false).map(next =>
                <ActionForm key={`${w.version}-${next}`} title={`${actionLabel(w, next)}: ${w.title}`}
                  submit={actionLabel(w, next)} onSuccess={refresh} onSubmit={() =>
                    post(api, `/work-orders/${w.id}/transitions`, { status: next, version: w.version })}>{null}</ActionForm>)}
                <Link href={workOrdersHref(buildingId, w.id)}>Details, notes & photos</Link>
              </td>
            </tr>;
          })}</tbody></table></div>}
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
      {map.data && work.data && <FloorMap map={{ ...map.data, occupiedUnitIds: null,
        openWorkOrderUnitIds: pending.map(w => w.unitId) }} />}
      <p className="muted">Orange highlights your open assignments, regardless of queue filters. Read-only; no occupancy data shown.</p>
      {work.error ? <p>Assigned locations cannot be highlighted until the queue is available.</p> : null}
      <Link href={workspaceUrl('/map', buildingId)}>Open floor map</Link>
    </Widget>
  </>;
}
