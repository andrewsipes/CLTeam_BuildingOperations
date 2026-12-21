import { post, put, read } from './workspace-api';
import React, { useOptimistic, useRef, useState } from 'react';
import Link from 'next/link';
import { ApiError, type FieldErrors } from './api';
import { RouteStatus } from './route-status';
import { all, permits, readsBuilding, useApplication } from './context';
import { WorkOrder, WorkStatus } from './types';
import { ActionForm, Collection, date, ErrorMessage, Field, text, useLoad } from './ui';
import { useMap } from './pages';
import { workOrdersHref } from './work-order-navigation';

const transitions: Record<WorkStatus, WorkStatus[]> = {
  Submitted: ['Triaged', 'Cancelled'], Triaged: ['Assigned', 'Cancelled'],
  Assigned: ['InProgress', 'Cancelled'], InProgress: ['OnHold', 'Resolved'],
  OnHold: ['InProgress'],
  Resolved: ['Closed', 'InProgress'], Closed: [], Cancelled: [],
};
export const workStatusLabel = (status: WorkStatus) => status === 'Cancelled' ? 'Rejected' :
  status === 'InProgress' ? 'In progress' : status === 'OnHold' ? 'On hold' : status;
export const actionLabel = (work: WorkOrder, next: WorkStatus) => {
  switch (next) {
    case 'Cancelled': return 'Reject repair';
    case 'Closed': return 'Confirm and close';
    case 'InProgress': return work.status === 'Resolved' ? 'Reopen repair' : work.status === 'OnHold' ? 'Resume work' : 'Start work';
    case 'Triaged': return 'Triage repair';
    case 'Assigned': return 'Mark assigned';
    case 'OnHold': return 'Put on hold';
    case 'Resolved': return 'Resolve repair';
    default: return next;
  }
};
export function availableTransitions(work: WorkOrder, manager: boolean, technician: boolean, own: boolean, canReopen = true) {
  return transitions[work.status].filter(next => (next !== 'Assigned' || !!work.technicianId) &&
    (next !== 'InProgress' || work.status !== 'Resolved' || canReopen) &&
    ((manager && ['Triaged', 'Cancelled'].includes(next)) ||
    (technician && work.status !== 'Resolved' && ['InProgress', 'OnHold', 'Resolved'].includes(next)) ||
    (own && work.status === 'Resolved' && ['Closed', 'InProgress'].includes(next))));
}

function validateRepair(data: FormData) {
  const errors: Record<string, string[]> = {};
  const title = text(data, 'title');
  const description = text(data, 'description');
  if (!title.trim() || title.length > 160) errors.title = ['Enter a repair title of 1–160 characters.'];
  if (!description.trim() || description.length > 4000) errors.description = ['Enter a repair description of 1–4000 characters.'];
  return errors;
}

export function MaintenancePage() {
  const { api, profile, buildingId, revision, refresh } = useApplication();
  const [status, setStatus] = useState('');
  const [sort, setSort] = useState('newest');
  const [search, setSearch] = useState('');
  const [reportUnit, setReportUnit] = useState('');
  const [reportBuilding, setReportBuilding] = useState(buildingId);
  if (reportBuilding !== buildingId) {
    setReportBuilding(buildingId);
    setReportUnit('');
  }
  const path = `/work-orders?${new URLSearchParams({ ...(buildingId ? { buildingId } : {}), ...(status ? { status } : {}), sort, search })}` as const;
  const canSubmit = readsBuilding(profile, buildingId) || permits(profile, 'Resident', buildingId);
  const units = useLoad(() => buildingId && canSubmit ? all(api, `/buildings/${buildingId}/maintenance-units`) : Promise.resolve([]),
    [api, buildingId, canSubmit, revision]);
  const manager = permits(profile, 'BuildingManager', buildingId);
  const residents = useLoad(() => buildingId && manager
    ? all(api, `/buildings/${buildingId}/residents?current=true${reportUnit ? `&unitId=${reportUnit}` : ''}`) : Promise.resolve([]),
    [api, buildingId, manager, reportUnit, revision]);
  const categories = useLoad(() => canSubmit ? read(api, '/maintenance-categories') : Promise.resolve([]),
    [api, canSubmit, revision]);
  return <><h1>Maintenance</h1><p>Follow a repair from submission to resolution, with a recorded history.</p>
    <section className="card" aria-label="Find a repair"><h2>Find a repair</h2><div className="filters">
      <Field label="Search repairs"><input value={search} onChange={e => setSearch(e.target.value)} /></Field>
      <Field label="Status"><select value={status} onChange={e => setStatus(e.target.value)}><option value="">All statuses</option>
        {(Object.keys(transitions) as WorkStatus[]).map(s => <option key={s} value={s}>{workStatusLabel(s)}</option>)}</select></Field>
      <Field label="Sort"><select value={sort} onChange={e => setSort(e.target.value)}><option value="newest">Newest first</option><option value="due">Due first</option></select></Field>
      <button onClick={refresh}>Refresh</button>
    </div><p className="muted">Filter the list, then open a repair to manage it.</p></section>
    <Collection api={api} revision={revision} path={path} columns={['Repair', 'Status', 'Priority', 'Due']}>
      {w => <><td><Link href={workOrdersHref(buildingId, w.id)}>{w.title}</Link></td><td><span className="badge">{workStatusLabel(w.status)}</span></td><td>{w.priority}</td><td>{date(w.dueAt)}{w.slaBreached && ' · SLA breached'}</td></>}
    </Collection>
    {buildingId && canSubmit && <ActionForm title="Report a repair" submit="Submit repair" onSuccess={refresh} validate={validateRepair}
      onSubmit={f => post(api, '/work-orders', { unitId: text(f, 'unit'), title: text(f, 'title'), description: text(f, 'description'),
        reportedBy: text(f, 'resident') || null, categoryId: text(f, 'category') || null })}>
      <ErrorMessage error={units.error} />
      {units.loading && <p role="status">Loading eligible units...</p>}
      <Field label="Unit or shared space" errorKey="unitId"><select name="unit" required value={reportUnit} onChange={e => setReportUnit(e.target.value)}><option value="">Select a unit</option>
        {units.data?.map(u => <option key={u.id} value={u.id}>{u.number}{u.isCommonSpace ? ' (shared)' : ''}</option>)}
      </select></Field>
      {manager && <><ErrorMessage error={residents.error} />
        {residents.loading && <p role="status">Loading resident choices...</p>}
        {residents.data && !residents.data.some(p => p.accountId) && <p>No eligible resident accounts.</p>}
        <Field label="On behalf of resident" errorKey="reportedBy"><select name="resident"><option value="">My request</option>
        {residents.data?.filter(p => p.accountId).map(p => <option key={p.id} value={p.accountId!}>{p.displayName}</option>)}
      </select></Field></>}
      <ErrorMessage error={categories.error} />
      {categories.loading && <p role="status">Loading maintenance categories...</p>}
      {categories.data?.length === 0 && <p>No maintenance categories configured.</p>}
      <Field label="Maintenance category" errorKey="categoryId"><select name="category"><option value="">Uncategorized</option>
        {categories.data?.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
      </select></Field>
      <p className="muted">Residents can submit only for their current leased unit or their building&apos;s shared spaces.</p>
      {!units.loading && units.data?.length === 0 && <p role="status">No eligible units. A building manager must record your current household membership and lease first.</p>}
      <Field label="Short title"><input name="title" required maxLength={160} /></Field>
      <Field label="What needs repair?"><textarea name="description" required maxLength={4000} /></Field>
    </ActionForm>}</>;
}

function isWorkStatus(value: string): value is WorkStatus {
  return Object.hasOwn(transitions, value);
}

function RepairManagement({ work, canReopen, commentPending }: {
  work: WorkOrder; canReopen: boolean; commentPending: boolean;
}) {
  const { api, profile, revision, refresh } = useApplication();
  const manager = permits(profile, 'BuildingManager', work.buildingId);
  const triage = readsBuilding(profile, work.buildingId);
  const technician = work.technicianId === profile.id && permits(profile, 'Technician', work.buildingId);
  const own = work.reportedBy === profile.id && permits(profile, 'Resident', work.buildingId);
  const allowed = availableTransitions(work, triage, technician, own, canReopen);
  const technicians = useLoad(() => triage ? all(api, `/buildings/${work.buildingId}/technicians`) : Promise.resolve([]),
    [api, triage, work.buildingId, revision]);
  const inFlight = useRef(false);
  const [pending, showPending] = useOptimistic(false, () => true);
  async function save<T>(operation: () => Promise<T>) {
    if (inFlight.current) throw new Error('Wait for the current repair update to finish.');
    inFlight.current = true;
    showPending(true);
    try { return await operation(); }
    finally { inFlight.current = false; }
  }
  return <section className="card" aria-label="Repair management"><h2>Repair management</h2>
    <fieldset disabled={pending || commentPending}>
      <button type="button" onClick={refresh}>Refresh repair</button>
      {manager && <p className="muted">Building managers can set any repair status, including reopening closed or rejected repairs.
        Assigned requires an eligible technician. Every status change is recorded and notifies the reporter.</p>}
      <div className="form-grid">
        {manager ? <ActionForm title="Update status" submit="Update status" onSuccess={refresh}
          validate={(form): FieldErrors => text(form, 'status') === work.status ? { status: ['Choose a different repair status.'] } : {}}
          onSubmit={form => save(() => {
            const status = text(form, 'status');
            if (!isWorkStatus(status)) throw new Error('Select a valid repair status.');
            return post(api, `/work-orders/${work.id}/transitions`, { status, version: work.version });
          })}>
          <Field label="Repair status" errorKey="status"><select name="status" required defaultValue={work.status}>
            {Object.keys(transitions).filter(isWorkStatus).map(status =>
              <option key={status} value={status}>{workStatusLabel(status)}</option>)}
          </select></Field>
          {!work.technicianId && <p className="muted">To enter Assigned, first triage the repair and assign a technician below.</p>}
        </ActionForm> : allowed.map(next => <ActionForm key={next} title={actionLabel(work, next)} submit={actionLabel(work, next)}
          destructive={next === 'Cancelled'} onSuccess={refresh} onSubmit={() =>
            save(() => post(api, `/work-orders/${work.id}/transitions`, { status: next, version: work.version }))}>
          {next === 'Closed' && <p>Confirm that the repair is complete. Only a building manager can change a closed repair.</p>}
          {next === 'InProgress' && work.status === 'Resolved' && <p>The issue remains unresolved. Return it to the assigned technician.</p>}
          <p className="muted">If someone else updates this repair first, refresh before trying again.</p>
        </ActionForm>)}
        {triage && (manager || !['Resolved', 'Closed', 'Cancelled'].includes(work.status)) &&
          <ActionForm title="Change priority" submit="Change priority" onSuccess={refresh}
            onSubmit={form => save(() => {
              const priority = text(form, 'priority');
              if (priority !== 'Low' && priority !== 'Normal' && priority !== 'High' && priority !== 'Urgent')
                throw new Error('Select a valid repair priority.');
              return put(api, `/work-orders/${work.id}/priority`, { priority, version: work.version });
            })}>
            <Field label="Priority"><select name="priority" defaultValue={work.priority}>
              {['Low', 'Normal', 'High', 'Urgent'].map(priority => <option key={priority}>{priority}</option>)}
            </select></Field>
          </ActionForm>}
        {triage && ['Triaged', 'Assigned'].includes(work.status) &&
          <ActionForm title="Assign technician" submit={work.status === 'Assigned' ? 'Save assignment' : 'Assign technician'}
            onSuccess={refresh} onSubmit={form =>
              save(() => put(api, `/work-orders/${work.id}/assignment`, { technicianId: text(form, 'technician'), version: work.version }))}>
            <ErrorMessage error={technicians.error} />
            {technicians.loading && <p role="status">Loading technician choices...</p>}
            {!!technicians.error && <button type="button" onClick={refresh}>Retry loading technicians</button>}
            {technicians.data?.length === 0 && <p>No technicians are available for this building.</p>}
            <Field label="Building technician" errorKey="technicianId"><select name="technician" required defaultValue={work.technicianId || ''}>
              <option value="">Choose technician</option>
              {technicians.data?.map(technician => <option key={technician.id} value={technician.id}>{technician.displayName}</option>)}
            </select></Field>
            <p className="muted">Saving sets the technician and marks triaged work Assigned. The assigned technician can then start work.</p>
          </ActionForm>}
      </div>
    </fieldset>
  </section>;
}

export function WorkOrderPage({ id, dedicatedRoute = false }: { id: string; dedicatedRoute?: boolean }) {
  const { api, profile, buildingId, revision, refresh, download } = useApplication();
  const [failure, setFailure] = useState<unknown>();
  const commentInFlight = useRef(false);
  const [pendingComment, showPendingComment] = useOptimistic<string | null, string>(null, (_, text) => text);
  const detail = useLoad(() => read(api, `/work-orders/${id}`), [api, id, revision]);
  const work = detail.data?.workOrder;
  const manager = !!work && permits(profile, 'BuildingManager', work.buildingId);
  const admin = permits(profile, 'Administrator');
  const technician = !!work && work.technicianId === profile.id && permits(profile, 'Technician', work.buildingId);
  const canReadNotes = !!work && (admin || manager || technician);
  const notes = useLoad(() => canReadNotes ? read(api, `/work-orders/${id}/internal-notes?pageSize=100`) : Promise.resolve(null),
    [api, id, revision, canReadNotes]);
  const map = useMap();
  const unit = map.data?.units.find(u => u.id === work?.unitId);
  if (detail.error instanceof ApiError && (detail.error.status === 403 || detail.error.status === 404)) {
    return <RouteStatus status={detail.error.status} message={detail.error.message} />;
  }
  if (!work) return <><h1>Repair details</h1><ErrorMessage error={detail.error} />
    {detail.loading && <p role="status">Loading repair...</p>}
    {!!detail.error && <button onClick={refresh}>Retry loading repair</button>}
  </>;
  const own = work.reportedBy === profile.id && permits(profile, 'Resident', work.buildingId);
  const writes = manager || technician || own;
  return <>{dedicatedRoute ? <Link href={workOrdersHref(buildingId)}>Back to maintenance</Link> :
    <a href="#work-orders">Back to maintenance</a>}
    <h1>{work.title}</h1>
    <ErrorMessage error={failure} />
    {detail.data!.unitArchived ? <p>This unit was removed from active use. Its repair history is retained; new work and assignments require restoring the original unit.</p> :
      <RepairManagement key={`${work.id}-${work.version}`} work={work}
        canReopen={detail.data!.canReopen === true} commentPending={pendingComment !== null} />}
    <section className="card"><div className="section-heading"><span className="badge">Status: {workStatusLabel(work.status)}</span><strong>{work.priority} priority</strong></div>
      <p><strong>Assigned technician:</strong> {detail.data!.assignedTechnician?.displayName ||
        (work.technicianId ? 'Technician name unavailable' : 'Unassigned')}</p>
      <p className="preserve">{work.description}</p>
      <p>Unit: {unit?.number || (buildingId && map.loading ? 'Loading unit name...' : 'Unit name unavailable')}</p>
      <ErrorMessage error={map.error} />
      <p>Deadline: {date(work.dueAt)}</p>
      <p className="muted">Refresh repair after another person updates it. Building managers can override the repair status.
        Otherwise, staff reject before work starts, assigned technicians record progress, and the reporting resident confirms closure or reopens after resolution.</p>
      {work.status === 'Resolved' && <>
        {detail.data!.reopenUntil && <p>Reopen deadline: {date(detail.data!.reopenUntil)}</p>}
        {own && !detail.data!.canReopen && <p>The seven-day reopen window has ended. You can confirm closure or submit a new request.</p>}
      </>}
      {!detail.data!.unitArchived && work.status === 'Closed' && <p>This repair is closed. A building manager can update its status if further work is needed.</p>}
      {work.status === 'Cancelled' && <p>This repair was rejected.</p>}
      {!detail.data!.unitArchived && work.status === 'Triaged' && <p>{readsBuilding(profile, work.buildingId)
        ? 'Save Assign technician to set the assignee and move this repair to Assigned in one step.'
        : 'Waiting for a building manager or administrator to complete the technician assignment.'}</p>}
    </section>
    <section className="card"><h2>Status history</h2>{detail.data!.history.length === 0 ? <p>No status history recorded.</p> :
      <ol className="timeline">{detail.data!.history.map((h, index) =>
      <li key={`${h.at}-${index}`}><strong>{workStatusLabel(h.status)}</strong><span>{date(h.at)}</span>
        {h.actorName && <span>by {h.actorName}</span>}</li>)}</ol>}</section>
    <section className="card"><h2>Resident-visible comments</h2>
      {detail.data!.comments.length === 0 && !pendingComment && <p>No comments yet.</p>}
      {detail.data!.comments.map(c => <article key={c.id}><p className="preserve">{c.text}</p>
        <small>{c.authorName || 'Author unavailable'} · {date(c.at)}</small></article>)}
      {pendingComment && <article><p className="preserve">{pendingComment}</p><small role="status">Sending comment...</small></article>}
    </section>
    {writes && <ActionForm title="Add public comment" onSuccess={refresh} onSubmit={async f => {
      if (commentInFlight.current) throw new Error('A comment is already being sent.');
      const comment = text(f, 'text');
      commentInFlight.current = true;
      try {
        showPendingComment(comment.trim());
        return await post(api, `/work-orders/${id}/comments`, { text: comment });
      } finally {
        commentInFlight.current = false;
      }
    }}>
      <Field label="Comment (visible to the resident)"><textarea name="text" required maxLength={4000} /></Field>
      <p className="muted">If the connection drops while sending, refresh the repair before trying again to check whether the comment was saved.</p>
    </ActionForm>}
    {(admin || manager || technician) && <>
      <section className="card private"><h2>Private staff notes</h2><p>These notes are not returned to residents.</p>
        <ErrorMessage error={notes.error} />
        {notes.loading && <p role="status">Loading staff notes...</p>}
        {notes.data?.items.length === 0 && <p>No private staff notes yet.</p>}
        {notes.data?.items.map(n => <article key={n.id}><p className="preserve">{n.text}</p>
          <small>{n.authorName || 'Author unavailable'} · {date(n.at)}</small></article>)}
        {(notes.data?.total || 0) > 100 && <p>Showing the first 100 notes in chronological order.</p>}
      </section>
      {(manager || technician) && <ActionForm title="Add private staff note" onSuccess={refresh} onSubmit={f => post(api, `/work-orders/${id}/internal-notes`, { text: text(f, 'text') })}>
        <Field label="Private note"><textarea name="text" required maxLength={4000} /></Field>
      </ActionForm>}
    </>}
    <section className="card"><h2>Attachments</h2>
      {detail.data!.attachments.length === 0 && <p>No attachments yet.</p>}
      {detail.data!.attachments.map(a =>
      <button key={a.id} onClick={() => download(`/work-orders/${id}/attachments/${a.id}`, `repair-image.${a.contentType === 'image/png' ? 'png' : 'jpg'}`).catch(setFailure)}>
        Download {a.contentType === 'image/png' ? 'PNG' : 'JPEG'} image</button>)}</section>
    {writes && <ActionForm title="Attach a repair image" onSuccess={refresh} onSubmit={async f => {
      const file = f.get('file');
      if (!(file instanceof File) || file.size === 0 || file.size > 2 * 1024 * 1024) throw new Error('Choose a nonempty PNG or JPEG up to 2 MiB.');
      const form = new FormData(); form.set('file', file);
      return post(api, `/work-orders/${id}/attachments`, form);
    }}>
      <Field label="PNG or JPEG, maximum 2 MiB"><input type="file" name="file" accept="image/png,image/jpeg" required /></Field>
    </ActionForm>}
  </>;
}
