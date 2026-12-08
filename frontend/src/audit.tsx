import React, { useState } from 'react';
import { permits, readsBuilding, useApplication } from './context';
import { Collection, ErrorMessage, Field } from './ui';

const emptyFilters = { entityType: '', entityId: '', actor: '', action: '', from: '', through: '', search: '', sort: 'newest' };

function auditPath(buildingId: string, filters: typeof emptyFilters): '/audit' | `/audit?${string}` {
  const query = new URLSearchParams();
  if (buildingId) query.set('buildingId', buildingId);
  for (const key of ['entityType', 'entityId', 'actor', 'action', 'search'] as const) {
    if (filters[key].trim()) query.set(key, filters[key].trim());
  }
  if (filters.from) query.set('from', `${filters.from}T00:00:00.000Z`);
  if (filters.through) {
    const until = new Date(`${filters.through}T00:00:00.000Z`);
    until.setUTCDate(until.getUTCDate() + 1);
    query.set('until', until.toISOString());
  }
  if (filters.sort !== 'newest') query.set('sort', filters.sort);
  return query.size ? `/audit?${query}` : '/audit';
}

export function AuditPage() {
  const { profile, buildingId } = useApplication();
  const admin = permits(profile, 'Administrator');
  if (!readsBuilding(profile, buildingId) || (!buildingId && !admin)) return <p>Select a building you manage.</p>;
  return <AuditViewer key={`${profile.id}:${buildingId}:${admin}`} initialBuildingId={buildingId} admin={admin} />;
}

function AuditViewer({ initialBuildingId, admin }: { initialBuildingId: string; admin: boolean }) {
  const { api, buildings, revision, download, refresh } = useApplication();
  const [buildingId, setBuildingId] = useState(initialBuildingId);
  const [draft, setDraft] = useState(emptyFilters);
  const [applied, setApplied] = useState(emptyFilters);
  const [pageSize, setPageSize] = useState(25);
  const [queryVersion, setQueryVersion] = useState(0);
  const [error, setError] = useState<unknown>();
  const path = auditPath(buildingId, applied);
  const input = (key: keyof typeof emptyFilters, value: string) => setDraft(current => ({ ...current, [key]: value }));
  return <><h1>Audit & export</h1>
    <p>Filter audit records below. Dates include the whole selected day in UTC. Filters and search combine; results and totals are calculated by the server.</p>
    {admin && <Field label="Audit building"><select value={buildingId} onChange={event => {
      setBuildingId(event.target.value); setError(undefined);
    }}>
      <option value="">All records (including sign-ins and rejected attempts)</option>
      {buildings.map(building => <option key={building.id} value={building.id}>{building.name}</option>)}
    </select></Field>}
    <form aria-label="Audit filters" onSubmit={event => {
      event.preventDefault();
      if (draft.from && draft.through && draft.from > draft.through) {
        setError(new Error('The through date must be on or after the from date.')); return;
      }
      setError(undefined); setApplied({ ...draft }); setQueryVersion(current => current + 1);
    }}>
      <div className="form-grid">
        <Field label="Entity type"><input value={draft.entityType} maxLength={80} placeholder="For example, WorkOrder"
          onChange={event => input('entityType', event.target.value)} /></Field>
        <Field label="Entity ID"><input value={draft.entityId} placeholder="Optional record GUID"
          pattern="[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}"
          onChange={event => input('entityId', event.target.value)} /></Field>
        <Field label="Actor"><input value={draft.actor} maxLength={200} placeholder="Name, account GUID, System or Anonymous"
          onChange={event => input('actor', event.target.value)} /></Field>
        <Field label="Action contains"><input value={draft.action} maxLength={100} placeholder="For example, work_order"
          onChange={event => input('action', event.target.value)} /></Field>
        <Field label="From date (UTC)"><input type="date" min="0001-01-01" max="9999-12-31" value={draft.from}
          onChange={event => input('from', event.target.value)} /></Field>
        <Field label="Through date (UTC)"><input type="date" min="0001-01-01" max="9999-12-30" value={draft.through}
          onChange={event => input('through', event.target.value)} /></Field>
        <Field label="Search audit metadata"><input value={draft.search} maxLength={200} placeholder="Action, entity, actor or correlation ID"
          onChange={event => input('search', event.target.value)} /></Field>
        <Field label="Audit order"><select value={draft.sort} onChange={event => input('sort', event.target.value)}>
          <option value="newest">Newest first</option><option value="oldest">Oldest first</option>
        </select></Field>
      </div>
      <button type="submit" className="primary">Apply filters</button>
      <button type="button" onClick={() => {
        setDraft(emptyFilters); setApplied(emptyFilters); setError(undefined); setQueryVersion(current => current + 1);
      }}>Clear filters</button>
    </form>
    <ErrorMessage error={error} />
    <Field label="Audit records per page"><select value={pageSize} onChange={event => setPageSize(Number(event.target.value))}>
      {[25, 50, 100].map(size => <option key={size} value={size}>{size}</option>)}
    </select></Field>
    <button onClick={refresh}>Refresh audit records</button>
    {buildingId && <button onClick={() => download(`/buildings/${buildingId}/work-orders.csv`, 'work-orders.csv').catch(setError)}>Download work-order CSV</button>}
    <p>Historical fields marked Unknown were not captured at the time. Failure records identify whether an operation committed.
      Entity filters match the primary audited entity; change sets can also describe related entities.
      Search excludes change-set contents. Announcement text and other sensitive values may be redacted.</p>
    <Collection key={queryVersion} api={api} path={path} revision={revision} pageSize={pageSize}
      columns={['When (UTC)', 'Action', 'Performed by', 'Entity', 'Outcome', 'Changes', 'Correlation ID']}>
      {a => <><td><time dateTime={a.at}>{new Date(a.at).toISOString()}</time></td>
        <td>{a.action.replaceAll('.', ' ')}</td>
        <td>{a.actorName || 'Name unavailable'}<br />{a.actorType}{a.actorId && <><br /><code>{a.actorId}</code></>}</td>
        <td>{a.entityType}<br /><code>{a.resourceId}</code></td><td>{a.outcome}</td>
        <td><details><summary>View change set</summary><pre className="preserve">{a.changesJson}</pre></details></td>
        <td><code>{a.correlationId}</code></td></>}
    </Collection></>;
}
