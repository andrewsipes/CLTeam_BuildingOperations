import React, { useState } from 'react';
import { all, permits, useApplication } from './context';
import { Person, TextEntry, WorkDetail, WorkOrder, WorkStatus } from './types';
import { ActionForm, Collection, date, ErrorMessage, Field, text, useLoad } from './ui';
import { UnitOptions, useMap } from './pages';

const transitions: Record<WorkStatus, WorkStatus[]> = {
  Submitted: ['Triaged', 'Cancelled'], Triaged: ['Assigned', 'Cancelled'],
  Assigned: ['InProgress', 'Cancelled'], InProgress: ['Resolved', 'Cancelled'],
  Resolved: ['Closed', 'InProgress'], Closed: [], Cancelled: [],
};
export function availableTransitions(work: WorkOrder, manager: boolean, technician: boolean, own: boolean) {
  return transitions[work.status].filter(next => manager || (technician && ['InProgress', 'Resolved'].includes(next)) ||
    (own && next === 'Closed'));
}

export function MaintenancePage() {
  const { api, profile, buildingId, revision, refresh } = useApplication();
  const [status, setStatus] = useState('');
  const [sort, setSort] = useState('newest');
  const [search, setSearch] = useState('');
  const path = `/work-orders?${new URLSearchParams({ ...(buildingId ? { buildingId } : {}), ...(status ? { status } : {}), sort, search })}`;
  const map = useMap();
  const canSubmit = permits(profile, 'BuildingManager', buildingId) || permits(profile, 'Resident', buildingId);
  return <><h1>Maintenance</h1><p>Follow a repair from submission to resolution, with a recorded history.</p>
    <ErrorMessage error={map.error} /><div className="filters">
      <Field label="Search repairs"><input value={search} onChange={e => setSearch(e.target.value)} /></Field>
      <Field label="Status"><select value={status} onChange={e => setStatus(e.target.value)}><option value="">All statuses</option>
        {Object.keys(transitions).map(s => <option key={s}>{s}</option>)}</select></Field>
      <Field label="Sort"><select value={sort} onChange={e => setSort(e.target.value)}><option value="newest">Newest first</option><option value="due">Due first</option></select></Field>
      <button onClick={refresh}>Refresh</button>
    </div>
    <Collection<WorkOrder> api={api} revision={revision} path={path} columns={['Repair', 'Status', 'Priority', 'Due']}>
      {w => <><td><a href={`#work-orders/${w.id}`}>{w.title}</a></td><td><span className="badge">{w.status}</span></td><td>{w.priority}</td><td>{date(w.dueAt)}{w.slaBreached && ' · SLA breached'}</td></>}
    </Collection>
    {buildingId && canSubmit && <ActionForm title="Report a repair" submit="Submit repair" onSuccess={refresh}
      onSubmit={f => api('/work-orders', 'POST', { unitId: text(f, 'unit'), title: text(f, 'title'), description: text(f, 'description') })}>
      <Field label="Unit or shared space"><select name="unit" required><UnitOptions /></select></Field>
      <p className="muted">Residents can submit only for their current leased unit or their building&apos;s shared spaces.</p>
      <Field label="Short title"><input name="title" required maxLength={160} /></Field>
      <Field label="What needs repair?"><textarea name="description" required maxLength={4000} /></Field>
    </ActionForm>}</>;
}

export function WorkOrderPage({ id }: { id: string }) {
  const { api, profile, revision, refresh, download } = useApplication();
  const [failure, setFailure] = useState<unknown>();
  const detail = useLoad(() => api<WorkDetail>(`/work-orders/${id}`), [api, id, revision]);
  const work = detail.data?.workOrder;
  const manager = !!work && permits(profile, 'BuildingManager', work.buildingId);
  const technician = !!work && work.technicianId === profile.id && permits(profile, 'Technician', work.buildingId);
  const technicians = useLoad(() => manager && work ? all<Person>(api, `/buildings/${work.buildingId}/technicians`) : Promise.resolve([]),
    [api, manager, work?.buildingId]);
  const notes = useLoad(() => manager || technician ? api<{ items: TextEntry[]; total: number }>(`/work-orders/${id}/internal-notes?pageSize=100`) : Promise.resolve(null),
    [api, id, revision, manager, technician]);
  const map = useMap();
  const unit = map.data?.units.find(u => u.id === work?.unitId);
  if (!work) return <><h1>Repair details</h1><ErrorMessage error={detail.error} />{detail.loading && <p role="status">Loading repair...</p>}</>;
  const allowed = availableTransitions(work, manager, technician, work.reportedBy === profile.id);
  return <><a href="#work-orders">Back to maintenance</a><h1>{work.title}</h1>
    <ErrorMessage error={failure || detail.error || technicians.error || notes.error} />
    <section className="card"><div className="section-heading"><span className="badge">{work.status}</span><strong>{work.priority} priority</strong></div>
      <p className="preserve">{work.description}</p><p>Unit: {unit?.number || work.unitId}</p><p>Deadline: {date(work.dueAt)}</p>
      <small>Repair ID: {work.id}</small>
    </section>
    <div className="form-grid">
      {allowed.length > 0 && <ActionForm title="Update repair status" onSuccess={refresh} onSubmit={f =>
        api(`/work-orders/${id}/transitions`, 'POST', { status: text(f, 'status'), version: work.version })}>
        <Field label="Next status"><select name="status" required>{allowed.map(s => <option key={s}>{s}</option>)}</select></Field>
        <p className="muted">If someone else updates this repair first, refresh before trying again.</p>
      </ActionForm>}
      {manager && ['Triaged', 'Assigned'].includes(work.status) && <ActionForm title="Assign technician" onSuccess={refresh}
        onSubmit={f => api(`/work-orders/${id}/assignment`, 'PUT', { technicianId: text(f, 'technician'), version: work.version })}>
        <Field label="Building technician"><select name="technician" required defaultValue={work.technicianId || ''}><option value="">Choose technician</option>
          {technicians.data?.map(t => <option key={t.id} value={t.id}>{t.displayName}</option>)}</select></Field>
        <p className="muted">Assign a technician, then set the repair status to Assigned.</p>
      </ActionForm>}
      {manager && !['Resolved', 'Closed', 'Cancelled'].includes(work.status) && <ActionForm title="Change priority" onSuccess={refresh}
        onSubmit={f => api(`/work-orders/${id}/priority`, 'PUT', { priority: text(f, 'priority'), version: work.version })}>
        <Field label="Priority"><select name="priority" defaultValue={work.priority}>{['Low', 'Normal', 'High', 'Urgent'].map(p => <option key={p}>{p}</option>)}</select></Field>
      </ActionForm>}
    </div>
    <section className="card"><h2>Status history</h2><ol className="timeline">{detail.data!.history.map((h, index) =>
      <li key={`${h.at}-${index}`}><strong>{h.status}</strong><span>{date(h.at)}</span></li>)}</ol></section>
    <section className="card"><h2>Resident-visible comments</h2>{detail.data!.comments.length === 0 && <p>No comments yet.</p>}
      {detail.data!.comments.map(c => <article key={c.id}><p className="preserve">{c.text}</p><small>{date(c.at)}</small></article>)}</section>
    <ActionForm title="Add public comment" onSuccess={refresh} onSubmit={f => api(`/work-orders/${id}/comments`, 'POST', { text: text(f, 'text') })}>
      <Field label="Comment (visible to the resident)"><textarea name="text" required maxLength={4000} /></Field>
    </ActionForm>
    {(manager || technician) && <>
      <section className="card private"><h2>Private staff notes</h2><p>These notes are not returned to residents.</p>
        {notes.data?.items.map(n => <article key={n.id}><p className="preserve">{n.text}</p><small>{date(n.at)}</small></article>)}
        {(notes.data?.total || 0) > 100 && <p>Showing the first 100 notes in chronological order.</p>}
      </section>
      <ActionForm title="Add private staff note" onSuccess={refresh} onSubmit={f => api(`/work-orders/${id}/internal-notes`, 'POST', { text: text(f, 'text') })}>
        <Field label="Private note"><textarea name="text" required maxLength={4000} /></Field>
      </ActionForm>
    </>}
    <section className="card"><h2>Attachments</h2>{detail.data!.attachments.map(a =>
      <button key={a.id} onClick={() => download(`/work-orders/${id}/attachments/${a.id}`, `repair-${a.id}.${a.contentType === 'image/png' ? 'png' : 'jpg'}`).catch(setFailure)}>
        Download {a.contentType === 'image/png' ? 'PNG' : 'JPEG'} image</button>)}</section>
    <ActionForm title="Attach a repair image" onSuccess={refresh} onSubmit={async f => {
      const file = f.get('file');
      if (!(file instanceof File) || file.size === 0 || file.size > 2 * 1024 * 1024) throw new Error('Choose a nonempty PNG or JPEG up to 2 MiB.');
      const form = new FormData(); form.set('file', file);
      return api(`/work-orders/${id}/attachments`, 'POST', form);
    }}>
      <Field label="PNG or JPEG, maximum 2 MiB"><input type="file" name="file" accept="image/png,image/jpeg" required /></Field>
    </ActionForm>
  </>;
}
