import React, { useRef, useState } from 'react';
import { permits, readsBuilding, useApplication } from './context';
import { BillingRun, CatalogEntry, Meter, Preview, Reading, Statement, StatementDetail, Tariff } from './types';
import { ActionForm, amount, Collection, ErrorMessage, Field, number, optional, text, today, useLoad } from './ui';
import { UnitOptions, useMap } from './pages';

export function BillingPage() {
  const { api, buildingId, profile, revision, refresh } = useApplication();
  const [statementId, setStatementId] = useState('');
  const [meterId, setMeterId] = useState('');
  const [editingMeter, setEditingMeter] = useState<Meter>();
  const [preview, setPreview] = useState<Preview[]>();
  const [issueBody, setIssueBody] = useState<unknown>();
  const [error, setError] = useState<unknown>();
  const [issuing, setIssuing] = useState(false);
  const [issued, setIssued] = useState(false);
  const [billingBuilding, setBillingBuilding] = useState(buildingId);
  if (billingBuilding !== buildingId) {
    setBillingBuilding(buildingId);
    setStatementId(''); setMeterId(''); setEditingMeter(undefined); setPreview(undefined);
    setIssueBody(undefined); setError(undefined); setIssued(false);
  }
  const map = useMap();
  const manager = !!buildingId && permits(profile, 'BuildingManager', buildingId);
  const reader = !!buildingId && readsBuilding(profile, buildingId);
  const resident = !!buildingId && permits(profile, 'Resident', buildingId);
  const catalog = useLoad(() => manager ? api<CatalogEntry[]>('/settings/catalog') : Promise.resolve([]), [api, manager, revision]);
  const utilities = catalog.data?.filter(c => c.kind === 'UtilityType' && c.enabled);
  const label = (id: string) => map.data?.units.find(u => u.id === id)?.number || 'Unit name unavailable';
  return <><h1>Billing & utilities</h1><p>All charges and balances are calculated by the backend. Payments here are simulations, not bank transactions.</p>
    <ErrorMessage error={map.error || catalog.error} /><Collection<Statement> api={api} revision={revision} path={`/statements${buildingId ? `?buildingId=${buildingId}` : ''}`}
      columns={['Unit', 'Statement total', 'Status', 'Details']}>
      {s => <><td>{label(s.unitId)}</td><td>{amount(s.total)}</td><td>{s.overdue ? 'Overdue' : 'Issued'}</td>
        <td><button onClick={() => setStatementId(s.id)}>View statement</button></td></>}
    </Collection>
    {statementId && <StatementView id={statementId} key={statementId} />}
    {manager && <>
      <h2>Issue a billing period</h2><p>The end date is exclusive. Every residential unit needs a lease covering the full period.
        Meters need readings at both boundaries. Review the preview before issuing immutable statements.</p>
      <ActionForm title="Calculate billing preview" submit="Preview charges" onChange={() => { setPreview(undefined); setIssueBody(undefined); }} onSubmit={async f => {
        setPreview(undefined); setIssueBody(undefined);
        const body = { buildingId, from: text(f, 'from'), until: text(f, 'until'), dueDate: text(f, 'due'),
          sharedCost: number(f, 'cost'), allocation: text(f, 'allocation') };
        const value = await api<Preview[]>('/billing-runs/preview', 'POST', body);
        setIssueBody({ ...body, expectedFingerprints: value.map(p => p.fingerprint) }); setPreview(value); setIssued(false);
        return value;
      }}>
        <Field label="Period starts"><input type="date" name="from" required /></Field>
        <Field label="Period ends (exclusive)"><input type="date" name="until" max={today()} required /></Field>
        <Field label="Payment due date"><input type="date" name="due" required /></Field>
        <Field label="Shared costs"><input type="number" name="cost" min="0" max="100000000" step="0.01" required defaultValue="0" /></Field>
        <Field label="Shared allocation"><select name="allocation"><option value="Equal">Equal per unit</option><option value="FloorArea">By floor area</option></select></Field>
      </ActionForm>
      {preview && <section className="card"><h3>Preview (not yet issued)</h3>
        {preview.map(p => <article key={p.unitId}><h4>Unit {label(p.unitId)} · {amount(p.total)}</h4>
          <ul>{p.lines.map((l, i) => <li key={i}>{l.description}: {amount(l.amount)}</li>)}</ul></article>)}
        <ErrorMessage error={error} />
        <button className="primary" disabled={issuing || issued} onClick={async () => {
          if (!window.confirm('Issue these statements? Financial contents cannot be edited after issuance.')) return;
          setIssuing(true); setError(undefined);
          try { await api('/billing-runs', 'POST', issueBody); setIssued(true); refresh(); }
          catch (reason) { setError(reason); }
          finally { setIssuing(false); }
        }}>{issuing ? 'Issuing...' : issued ? 'Statements issued' : 'Confirm and issue statements'}</button>
        <p className="muted">If issuance times out, retry this same preview. The API deduplicates the building and period.</p>
      </section>}
    </>}
    {(reader || resident) && <>
      <h2>Meters</h2>
      <Collection<Meter> api={api} revision={revision} path={`/meters?buildingId=${buildingId}`} columns={['Serial', 'Utility', 'Scope', 'State', 'Actions']}>
        {m => <><td>{m.serialNumber}</td><td>{m.utility}</td><td>{m.unitId ? `Unit ${label(m.unitId)}` : 'Shared building meter'}</td>
          <td>{m.retiredOn ? `Retired ${m.retiredOn}` : 'Active'}</td>
          <td><button onClick={() => setMeterId(m.id)}>View readings</button>
            {manager && <button aria-label={`Manage meter ${m.serialNumber}`} onClick={() => setEditingMeter(m)}>Manage meter</button>}</td></>}
      </Collection>
      {manager && editingMeter && <ActionForm key={`${editingMeter.id}-${editingMeter.version}`} title={`Edit meter ${editingMeter.serialNumber}`}
        onSuccess={() => { setEditingMeter(undefined); setPreview(undefined); setIssueBody(undefined); refresh(); }}
        onSubmit={f => api(`/meters/${editingMeter.id}`, 'PUT', {
          serialNumber: text(f, 'serial'), utility: text(f, 'utility'), unitId: optional(f, 'unit'),
          retiredOn: optional(f, 'retired'), version: editingMeter.version,
        })}>
        <Field label="Updated serial number"><input name="serial" defaultValue={editingMeter.serialNumber} maxLength={60} required /></Field>
        <Field label="Updated meter utility"><select name="utility" defaultValue={editingMeter.utility} required>
          {!utilities?.some(u => u.name === editingMeter.utility) && <option>{editingMeter.utility}</option>}
          {utilities?.map(u => <option key={u.id} value={u.name}>{u.name}</option>)}</select></Field>
        <Field label="Updated meter scope"><select name="unit" defaultValue={editingMeter.unitId || ''}>
          <option value="">Shared building meter</option><UnitOptions includeShared={false} /></select></Field>
        <Field label="Retirement date (optional)"><input name="retired" type="date" max={today()} defaultValue={editingMeter.retiredOn || ''} /></Field>
        <p>Readings and issued bills are retained. Utility and scope cannot change after readings exist. Record a final reading before retirement,
          and split billing periods at that date. Retired meters do not require later readings.</p>
        <button type="button" onClick={() => setEditingMeter(undefined)}>Cancel meter changes</button>
      </ActionForm>}
      {meterId && <section className="card"><h3>Meter readings</h3>
        <Collection<Reading> api={api} revision={revision} path={`/meters/${meterId}/readings`} columns={['Date', 'Reading']}>
          {r => <><td>{r.date}</td><td>{r.value}</td></>}
        </Collection>
        {(manager || resident) && <ActionForm title="Record meter reading" onSuccess={refresh} onSubmit={f => api(`/meters/${meterId}/readings`, 'POST', { date: text(f, 'date'), value: number(f, 'value') })}>
          <Field label="Reading date"><input name="date" type="date" max={today()} required /></Field>
          <Field label="Cumulative reading"><input name="value" type="number" min="0" max="1000000000" step="0.0001" required /></Field>
        </ActionForm>}
      </section>}
      {manager && <div className="form-grid">
        <ActionForm title="Add meter" onSuccess={refresh} onSubmit={f => api('/meters', 'POST', {
          buildingId, unitId: optional(f, 'unit'), serialNumber: text(f, 'serial'), utility: text(f, 'utility'),
        })}>
          <Field label="Serial number"><input name="serial" required maxLength={60} /></Field>
          <Field label="Utility"><select name="utility" required><option value="">Choose utility</option>
            {utilities?.map(u => <option key={u.id} value={u.name}>{u.name}</option>)}</select></Field>
          <Field label="Meter scope"><select name="unit"><option value="">Shared building meter</option><UnitOptions includeShared={false} /></select></Field>
        </ActionForm>
        <ActionForm title="Add utility tariff" onSuccess={refresh} onSubmit={f => api('/tariffs', 'POST', {
          buildingId, utility: text(f, 'utility'), effectiveFrom: text(f, 'from'), rate: number(f, 'rate'),
        })}>
          <Field label="Tariff utility"><select name="utility" required><option value="">Choose utility</option>
            {utilities?.map(u => <option key={u.id} value={u.name}>{u.name}</option>)}</select></Field>
          <Field label="Effective from"><input name="from" type="date" required /></Field>
          <Field label="Rate per unit"><input name="rate" type="number" min="0" max="1000000" step="0.0001" required /></Field>
        </ActionForm>
      </div>}
      {reader && <><h2>Tariff history</h2><Collection<Tariff> api={api} revision={revision} path={`/tariffs?buildingId=${buildingId}`} columns={['Utility', 'Effective from', 'Rate']}>
        {t => <><td>{t.utility}</td><td>{t.effectiveFrom}</td><td>{t.rate}</td></>}
      </Collection></>}
    </>}
    {reader && <><h2>Billing runs and common expenses</h2>
      <Collection<BillingRun> api={api} revision={revision} path={`/billing-runs?buildingId=${buildingId}`}
        columns={['From', 'Until', 'Common expenses', 'Allocation', 'Due']}>
        {r => <><td>{r.from}</td><td>{r.until}</td><td>{amount(r.sharedCost)}</td><td>{r.allocation}</td><td>{r.dueDate}</td></>}
      </Collection></>}
  </>;
}

export function StatementView({ id }: { id: string }) {
  const { api, revision, refresh, profile, buildingId } = useApplication();
  const detail = useLoad(() => api<StatementDetail>(`/statements/${id}`), [api, id, revision]);
  const attempt = useRef<{ amount: string; key: string } | undefined>(undefined);
  const [paid, setPaid] = useState(false);
  if (!detail.data) return <section className="card"><h2>Statement</h2><ErrorMessage error={detail.error} />{detail.loading && <p role="status">Loading statement...</p>}</section>;
  const { statement, lines, paid: totalPaid } = detail.data;
  const balance = Number((statement.total - totalPaid).toFixed(2));
  return <section className="card"><h2>Statement details</h2>
    <ul>{lines.map((l, index) => <li key={index}>{l.description}: {amount(l.amount)}</li>)}</ul>
    <dl><dt>Total</dt><dd>{amount(statement.total)}</dd><dt>Recorded payments</dt><dd>{amount(totalPaid)}</dd><dt>Outstanding</dt><dd>{amount(balance)}</dd></dl>
    {balance > 0 && (permits(profile, 'BuildingManager', buildingId) || permits(profile, 'Resident', buildingId)) &&
      <ActionForm title="Record simulated payment" submit="Simulate payment" onSubmit={async f => {
      const rawAmount = text(f, 'amount');
      if (!attempt.current || attempt.current.amount !== rawAmount)
        attempt.current = { amount: rawAmount, key: crypto.randomUUID() };
      const value = await api(`/statements/${id}/simulated-payments`, 'POST', {
        idempotencyKey: attempt.current.key, amount: number(f, 'amount'),
      });
      attempt.current = undefined; setPaid(true); refresh(); return value;
    }}>
      <Field label="Amount (simulation only)"><input type="number" name="amount" min="0.01" max={balance} step="0.01" required defaultValue={balance.toFixed(2)} /></Field>
      <p className="muted">Retrying the same amount in this form reuses the same payment key.</p>
    </ActionForm>}
    {paid && <button onClick={refresh}>Refresh statement balance</button>}
  </section>;
}
