import { post, put, read, withBuilding, type BillingInput } from './workspace-api';
import React, { useRef, useState } from 'react';
import { permits, readsBuilding, useApplication } from './context';
import { Meter, Preview } from './types';
import { ActionForm, amount, Collection, ErrorMessage, Field, number, optional, text, today, useLoad } from './ui';
import { UnitOptions, useMap } from './pages';

function validateBillingPeriod(data: FormData) {
  const errors: Record<string, string[]> = {};
  const from = text(data, 'from');
  const until = text(data, 'until');
  const due = text(data, 'due');
  if (until <= from) errors.until = ['The period must end after it starts.'];
  else if (until > today()) errors.until = ['The period must already be complete.'];
  else if (Date.parse(until) - Date.parse(from) > 366 * 86_400_000)
    errors.until = ['The period cannot exceed 366 days.'];
  if (due && due < until) errors.dueDate = ['The due date must be on or after the period end.'];
  return errors;
}

export function BillingPage() {
  const { api, buildingId, profile, revision, refresh } = useApplication();
  const [statementId, setStatementId] = useState('');
  const [meterId, setMeterId] = useState('');
  const [editingMeter, setEditingMeter] = useState<Meter>();
  const [preview, setPreview] = useState<Preview[]>();
  const [issueBody, setIssueBody] = useState<BillingInput>();
  const [error, setError] = useState<unknown>();
  const [issuing, setIssuing] = useState(false);
  const [issued, setIssued] = useState(false);
  const [expenses, setExpenses] = useState<number[]>([]);
  const expenseSequence = useRef(0);
  const [billingBuilding, setBillingBuilding] = useState(buildingId);
  if (billingBuilding !== buildingId) {
    setBillingBuilding(buildingId);
    setStatementId(''); setMeterId(''); setEditingMeter(undefined); setPreview(undefined);
    setIssueBody(undefined); setError(undefined); setIssued(false); setExpenses([]);
  }
  const map = useMap();
  const manager = !!buildingId && permits(profile, 'BuildingManager', buildingId);
  const reader = !!buildingId && readsBuilding(profile, buildingId);
  const resident = !!buildingId && permits(profile, 'Resident', buildingId);
  const settings = useLoad(() => manager ? read(api, `/buildings/${buildingId}/billing-settings`) : Promise.resolve(undefined),
    [api, buildingId, manager, revision]);
  const catalog = useLoad(() => manager ? read(api, '/settings/catalog') : Promise.resolve([]), [api, manager, revision]);
  const utilities = catalog.data?.filter(c => c.kind === 'UtilityType' && c.enabled);
  const label = (id: string) => map.data?.units.find(u => u.id === id)?.number ||
    (buildingId && map.loading ? 'Loading unit name...' : 'Unit name unavailable');
  return <><h1>Billing & utilities</h1><p>All charges and balances are calculated by the backend. Payments here are simulations, not bank transactions.</p>
    <ErrorMessage error={map.error} />
    {manager && <>
      <ErrorMessage error={catalog.error} />
      {catalog.loading && <p role="status">Loading utility types...</p>}
      {utilities?.length === 0 && <p>No enabled utility types configured.</p>}
    </>}
    <Collection api={api} revision={revision} path={withBuilding('/statements', buildingId)}
      columns={['Unit', 'Adjusted statement total', 'Status', 'Details']}>
      {s => <><td>{label(s.unitId)}</td><td>{amount(s.total + s.adjustmentTotal)}</td><td>{s.overdue ? 'Overdue' : 'Issued'}</td>
        <td><button onClick={() => setStatementId(s.id)}>View statement</button></td></>}
    </Collection>
    {statementId && <StatementView id={statementId} key={statementId} />}
    {manager && <>
      <h2>Payment terms</h2><ErrorMessage error={settings.error} />
      {settings.loading && <p role="status">Loading payment terms...</p>}
      {!!settings.error && <button onClick={refresh}>Retry loading payment terms</button>}
      {settings.data && <ActionForm key={`${buildingId}-${settings.data.version}`} title="Update payment terms"
        onSuccess={() => { setPreview(undefined); setIssueBody(undefined); refresh(); }}
        onSubmit={f => put(api, `/buildings/${buildingId}/billing-settings`,
          { dueDays: number(f, 'dueDays'), version: settings.data!.version })}>
        <Field label="Days after issue" errorKey="dueDays"><input name="dueDays" type="number" min="0" step="1" max="2147483647"
          defaultValue={settings.data.dueDays} required /></Field>
      </ActionForm>}
      <h2>Issue a billing period</h2><p>The end date is exclusive. Every residential unit needs a lease covering the full period.
        Meters need readings at both boundaries. Review the preview before issuing immutable statements.</p>
      <ActionForm title="Calculate billing preview" submit="Preview charges" validate={validateBillingPeriod}
        onChange={() => { setPreview(undefined); setIssueBody(undefined); }} onSubmit={async f => {
        setPreview(undefined); setIssueBody(undefined);
        const allocation = text(f, 'allocation');
        if (allocation !== 'Equal' && allocation !== 'FloorArea') throw new Error('Select a valid shared cost allocation.');
        const body: BillingInput = { buildingId, from: text(f, 'from'), until: text(f, 'until'), dueDate: optional(f, 'due'),
          sharedCost: number(f, 'cost'), allocation,
          expenses: expenses.map(id => ({ name: text(f, `expenseName${id}`), amount: number(f, `expenseAmount${id}`) })) };
        const value = await post(api, '/billing-runs/preview', body);
        setIssueBody({ ...body, expectedFingerprints: value.map(p => p.fingerprint) }); setPreview(value); setIssued(false);
        return value;
      }}>
        <Field label="Period starts"><input type="date" name="from" required /></Field>
        <Field label="Period ends (exclusive)"><input type="date" name="until" max={today()} required /></Field>
        <Field label="Payment due date (optional override)" errorKey="dueDate"><input type="date" name="due" /></Field>
        <p>Leave the date empty to use this building&apos;s payment terms. The preview shows the resolved due date.</p>
        <Field label="Shared costs" errorKey="sharedCost"><input type="number" name="cost" min="0" max="100000000" step="0.01" required defaultValue="0" /></Field>
        {expenses.map((id, index) => <fieldset key={id}><legend>Additional common expense {index + 1}</legend>
          <Field label={`Expense ${index + 1} name`} errorKey={`expenses[${index}].name`}><input name={`expenseName${id}`} maxLength={120} required /></Field>
          <Field label={`Expense ${index + 1} amount`} errorKey={`expenses[${index}].amount`}>
            <input name={`expenseAmount${id}`} type="number" min="0" max="100000000" step="0.01" required /></Field>
          <button type="button" onClick={() => { setExpenses(items => items.filter(item => item !== id)); setPreview(undefined); setIssueBody(undefined); }}>
            Remove expense {index + 1}</button>
        </fieldset>)}
        <button type="button" disabled={expenses.length >= 100} onClick={() => {
          setExpenses(items => [...items, expenseSequence.current++]); setPreview(undefined); setIssueBody(undefined);
        }}>Add common expense</button>
        <Field label="Shared allocation"><select name="allocation"><option value="Equal">Equal per unit</option><option value="FloorArea">By floor area</option></select></Field>
      </ActionForm>
      {preview && issueBody && <section className="card"><h3>Preview (not yet issued)</h3>
        {preview.map(p => <article key={p.unitId}><h4>Unit {label(p.unitId)} · {amount(p.total)}</h4><p>Payment due: {p.dueDate}</p>
          <ul>{p.lines.map((l, i) => <li key={i}>{l.description}: {amount(l.amount)}</li>)}</ul></article>)}
        <ErrorMessage error={error} />
        <button className="primary" disabled={issuing || issued} onClick={async () => {
          if (!window.confirm('Issue these statements? Financial contents cannot be edited after issuance.')) return;
          setIssuing(true); setError(undefined);
          try { await post(api, '/billing-runs', issueBody); setIssued(true); refresh(); }
          catch (reason) { setError(reason); }
          finally { setIssuing(false); }
        }}>{issuing ? 'Issuing...' : issued ? 'Statements issued' : 'Confirm and issue statements'}</button>
        <p className="muted">If issuance times out, retry this same preview. The API deduplicates the building and period.</p>
      </section>}
    </>}
    {(reader || resident) && <>
      <h2>Meters</h2>
      <Collection api={api} revision={revision} path={`/meters?buildingId=${buildingId}`} columns={['Serial', 'Utility', 'Measure', 'Installed', 'Scope', 'State', 'Actions']}>
        {m => <><td>{m.serialNumber}</td><td>{m.utility}</td><td>{m.unitOfMeasure || 'Unknown'}</td><td>{m.installedOn || 'Unknown'}</td><td>{m.unitId ? `Unit ${label(m.unitId)}` : 'Shared building meter'}</td>
          <td>{m.retiredOn ? `Retired ${m.retiredOn}` : 'Active'}</td>
          <td><button onClick={() => setMeterId(m.id)}>View readings</button>
            {manager && <button aria-label={`Manage meter ${m.serialNumber}`} onClick={() => setEditingMeter(m)}>Manage meter</button>}</td></>}
      </Collection>
      {manager && editingMeter && <ActionForm key={`${editingMeter.id}-${editingMeter.version}`} title={`Edit meter ${editingMeter.serialNumber}`}
        onSuccess={() => { setEditingMeter(undefined); setPreview(undefined); setIssueBody(undefined); refresh(); }}
        onSubmit={f => put(api, `/meters/${editingMeter.id}`, {
          serialNumber: text(f, 'serial'), utility: text(f, 'utility'), unitId: optional(f, 'unit'),
          retiredOn: optional(f, 'retired'), version: editingMeter.version,
          unitOfMeasure: text(f, 'measure'), installedOn: text(f, 'installed'),
        })}>
        <Field label="Updated serial number" errorKey="serialNumber"><input name="serial" defaultValue={editingMeter.serialNumber} maxLength={60} required /></Field>
        <Field label="Updated meter utility"><select name="utility" defaultValue={editingMeter.utility} required>
          {!utilities?.some(u => u.name === editingMeter.utility) && <option>{editingMeter.utility}</option>}
          {utilities?.map(u => <option key={u.id} value={u.name}>{u.name}</option>)}</select></Field>
        <Field label="Updated meter scope" errorKey="unitId"><select name="unit" defaultValue={editingMeter.unitId || ''}>
          <option value="">Shared building meter</option><UnitOptions includeShared={false} /></select></Field>
        <Field label="Updated unit of measure" errorKey="unitOfMeasure"><input name="measure" defaultValue={editingMeter.unitOfMeasure || ''} maxLength={20} required /></Field>
        <Field label="Installation date" errorKey="installedOn"><input name="installed" type="date" max={today()} defaultValue={editingMeter.installedOn || ''} required /></Field>
        <Field label="Retirement date (optional)"><input name="retired" type="date" max={today()} defaultValue={editingMeter.retiredOn || ''} /></Field>
        <p>Readings and issued bills are retained. Utility and scope cannot change after readings exist. Record a final reading before retirement,
          and split billing periods at that date. Retired meters do not require later readings.</p>
        <button type="button" onClick={() => setEditingMeter(undefined)}>Cancel meter changes</button>
      </ActionForm>}
      {meterId && <section className="card"><h3>Meter readings</h3>
        <Collection api={api} revision={revision} path={`/meters/${meterId}/readings`} columns={['Date', 'Period', 'Reading']}>
          {r => <><td>{r.date}</td><td>{r.periodFrom && r.periodUntil ? `${r.periodFrom} to ${r.periodUntil}` : 'Unknown historical period'}</td><td>{r.value}</td></>}
        </Collection>
        {(manager || resident) && <ActionForm title="Record meter reading" onSuccess={refresh} onSubmit={f => post(api, `/meters/${meterId}/readings`, {
          date: text(f, 'date'), value: number(f, 'value'), periodFrom: text(f, 'periodFrom'), periodUntil: text(f, 'periodUntil'),
        })}>
          <Field label="Reading period starts" errorKey="periodFrom"><input name="periodFrom" type="date" required /></Field>
          <Field label="Reading period ends" errorKey="periodUntil"><input name="periodUntil" type="date" required /></Field>
          <Field label="Reading date"><input name="date" type="date" max={today()} required /></Field>
          <Field label="Cumulative reading"><input name="value" type="number" min="0" max="1000000000" step="0.0001" required /></Field>
        </ActionForm>}
      </section>}
      {manager && <div className="form-grid">
        <ActionForm title="Add meter" onSuccess={refresh} onSubmit={f => post(api, '/meters', {
          buildingId, unitId: optional(f, 'unit'), serialNumber: text(f, 'serial'), utility: text(f, 'utility'),
          unitOfMeasure: text(f, 'measure'), installedOn: text(f, 'installed'),
        })}>
          <Field label="Serial number" errorKey="serialNumber"><input name="serial" required maxLength={60} /></Field>
          <Field label="Utility"><select name="utility" required><option value="">Choose utility</option>
            {utilities?.map(u => <option key={u.id} value={u.name}>{u.name}</option>)}</select></Field>
          <Field label="Meter scope" errorKey="unitId"><select name="unit"><option value="">Shared building meter</option><UnitOptions includeShared={false} /></select></Field>
          <Field label="Unit of measure" errorKey="unitOfMeasure"><input name="measure" placeholder="For example, m3 or kWh" maxLength={20} required /></Field>
          <Field label="Installed on" errorKey="installedOn"><input name="installed" type="date" max={today()} required /></Field>
        </ActionForm>
        <ActionForm title="Add utility tariff" onSuccess={refresh} onSubmit={f => post(api, '/tariffs', {
          buildingId, utility: text(f, 'utility'), effectiveFrom: text(f, 'from'), rate: number(f, 'rate'),
        })}>
          <Field label="Tariff utility"><select name="utility" required><option value="">Choose utility</option>
            {utilities?.map(u => <option key={u.id} value={u.name}>{u.name}</option>)}</select></Field>
          <Field label="Effective from" errorKey="effectiveFrom"><input name="from" type="date" required /></Field>
          <Field label="Rate per unit"><input name="rate" type="number" min="0" max="1000000" step="0.0001" required /></Field>
        </ActionForm>
      </div>}
      {reader && <><h2>Tariff history</h2><Collection api={api} revision={revision} path={`/tariffs?buildingId=${buildingId}`} columns={['Utility', 'Effective from', 'Rate']}>
        {t => <><td>{t.utility}</td><td>{t.effectiveFrom}</td><td>{t.rate}</td></>}
      </Collection></>}
    </>}
    {reader && <><h2>Billing runs and common expenses</h2>
      <Collection api={api} revision={revision} path={`/billing-runs?buildingId=${buildingId}`}
        columns={['From', 'Until', 'Common expenses', 'Allocation', 'Due']}>
        {r => <><td>{r.from}</td><td>{r.until}</td><td>{amount(r.sharedCost)}</td><td>{r.allocation}</td><td>{r.dueDate}</td></>}
      </Collection></>}
  </>;
}

export function StatementView({ id }: { id: string }) {
  const { api, revision, refresh, profile, buildingId } = useApplication();
  const detail = useLoad(() => read(api, `/statements/${id}`), [api, id, revision]);
  const attempt = useRef<{ input: string; key: string } | undefined>(undefined);
  const adjustmentAttempt = useRef<{ input: string; key: string } | undefined>(undefined);
  const [paid, setPaid] = useState(false);
  if (!detail.data) return <section className="card"><h2>Statement</h2><ErrorMessage error={detail.error} />
    {detail.loading && <p role="status">Loading statement...</p>}
    {!!detail.error && <button onClick={refresh}>Retry loading statement</button>}
  </section>;
  const { statement, lines, paid: totalPaid } = detail.data;
  const { balance, adjustedTotal, adjustments, dueDate, payments } = detail.data;
  const manager = permits(profile, 'BuildingManager', buildingId);
  return <section className="card"><h2>Statement details</h2>
    {lines.length === 0 ? <p>No charges on this statement.</p> :
      <ul>{lines.map((l, index) => <li key={index}>{l.description}: {amount(l.amount)}</li>)}</ul>}
    <dl><dt>Original issued total</dt><dd>{amount(statement.total)}</dd><dt>Adjusted total</dt><dd>{amount(adjustedTotal)}</dd>
      <dt>Payment due</dt><dd>{dueDate}</dd><dt>Recorded payments</dt><dd>{amount(totalPaid)}</dd>
      <dt>{balance < 0 ? 'Credit owed (not refunded)' : 'Outstanding'}</dt><dd>{amount(balance < 0 ? -balance : balance)}</dd></dl>
    <h3>Adjustments</h3>
    {adjustments.length === 0 ? <p>No adjustments.</p> : <ul>{adjustments.map(a =>
      <li key={a.id}>{amount(a.amount)}: {a.reason} · {new Date(a.at).toLocaleString()}</li>)}</ul>}
    <h3>Payment history (simulation only)</h3>
    {payments.length === 0 ? <p>No payments.</p> : <ul>{payments.map(p => <li key={p.id}>
      {amount(p.amount)} · {p.paymentDate ?? 'Unknown payment date (legacy)'} · {p.method ?? 'Unknown method (legacy)'} ·
      {' '}{p.reference ?? 'Unknown reference (legacy)'} · Recorded {new Date(p.at).toLocaleString()}
    </li>)}</ul>}
    {manager && <ActionForm title="Add statement adjustment" onSubmit={async f => {
      const input = JSON.stringify({ amount: number(f, 'amount'), reason: text(f, 'reason') });
      if (!adjustmentAttempt.current || adjustmentAttempt.current.input !== input)
        adjustmentAttempt.current = { input, key: crypto.randomUUID() };
      const value = await post(api, `/statements/${id}/adjustments`, {
        idempotencyKey: adjustmentAttempt.current.key, amount: number(f, 'amount'), reason: text(f, 'reason'),
      });
      adjustmentAttempt.current = undefined; refresh(); return value;
    }}>
      <Field label="Adjustment amount"><input type="number" name="amount" min="-100000000" max="100000000" step="0.01" required /></Field>
      <Field label="Adjustment reason"><input name="reason" maxLength={500} required /></Field>
      <p>Negative amounts are credits. Original charges remain unchanged; a credit does not execute a refund.</p>
    </ActionForm>}
    {balance > 0 && (permits(profile, 'BuildingManager', buildingId) || permits(profile, 'Resident', buildingId)) &&
      <ActionForm title="Record simulated payment" submit="Simulate payment" onSubmit={async f => {
      const payment = { amount: number(f, 'amount'), ...(manager ? {
        paymentDate: text(f, 'paymentDate'), method: text(f, 'method'), reference: text(f, 'reference'),
      } : {}) };
      const input = JSON.stringify(payment);
      if (!attempt.current || attempt.current.input !== input)
        attempt.current = { input, key: crypto.randomUUID() };
      const value = await post(api, `/statements/${id}/simulated-payments`, {
        idempotencyKey: attempt.current.key, ...payment,
      });
      attempt.current = undefined; setPaid(true); refresh(); return value;
    }}>
      <Field label="Amount (simulation only)"><input type="number" name="amount" min="0.01" max={balance} step="0.01" required defaultValue={balance.toFixed(2)} /></Field>
      {manager && <>
        <Field label="Payment date"><input type="date" name="paymentDate" max={today()} defaultValue={today()} required /></Field>
        <Field label="Payment method"><input name="method" maxLength={30} required /></Field>
        <Field label="Payment reference"><input name="reference" maxLength={120} required /></Field>
      </>}
      <p className="muted">{manager ? 'Record only a simulated receipt; no money is moved.' :
        'The fake provider supplies the date, method and reference; no money is moved.'} Retrying identical details reuses the same payment key.</p>
    </ActionForm>}
    {paid && <button onClick={refresh}>Refresh statement balance</button>}
  </section>;
}
