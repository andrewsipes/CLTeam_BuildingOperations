import { post, put, read, withBuilding, type BillingInput } from './workspace-api';
import React, { useRef, useState } from 'react';
import { permits, readsBuilding, useApplication } from './context';
import { Meter, Preview } from './types';
import { ActionForm, amount, ErrorMessage, Field, number, optional, text, today, useLoad } from './ui';
import { UnitOptions, useMap } from './pages';
import { MeterReadingsDialog } from './meter-readings-dialog';
import { BillingDialog } from './billing-dialog';
import { billingDate } from './billing-records';
import { ServerRecords } from './server-records';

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
  const [readingDialog, setReadingDialog] = useState<{ meter: Meter; mode: 'view' | 'record' }>();
  const readingOpener = useRef<HTMLButtonElement>(null);
  const [editingMeter, setEditingMeter] = useState<Meter>();
  const [preview, setPreview] = useState<Preview[]>();
  const [issueBody, setIssueBody] = useState<BillingInput>();
  const [error, setError] = useState<unknown>();
  const [issuing, setIssuing] = useState(false);
  const [issued, setIssued] = useState(false);
  const [dialog, setDialog] = useState<'terms' | 'period' | 'preview' | 'statement' | 'meter' | 'tariff' | 'edit-meter'>();
  const opener = useRef<HTMLButtonElement>(null);
  const [formPending, setFormPending] = useState(false);
  const [draftBody, setDraftBody] = useState<FormData>();
  const [previewSearch, setPreviewSearch] = useState('');
  const issuingRequest = useRef<symbol | undefined>(undefined);
  const scope = useRef({ buildingId, api });
  if (scope.current.buildingId !== buildingId || scope.current.api !== api)
    scope.current = { buildingId, api };
  const currentScope = scope.current;
  const draftValue = (name: string, fallback = '') => draftBody ? text(draftBody, name) : fallback;
  const pendingChanged = (pending: boolean) => {
    if (scope.current === currentScope) setFormPending(pending);
  };
  function current(action: () => void) {
    if (scope.current === currentScope) action();
  }
  const [expenses, setExpenses] = useState<number[]>([]);
  const expenseSequence = useRef(0);
  const [billingBuilding, setBillingBuilding] = useState(buildingId);
  if (billingBuilding !== buildingId) {
    setBillingBuilding(buildingId);
    setStatementId(''); setReadingDialog(undefined); setEditingMeter(undefined); setPreview(undefined);
    setIssueBody(undefined); setError(undefined); setIssued(false); setExpenses([]);
    setDialog(undefined); setDraftBody(undefined); setPreviewSearch(''); setFormPending(false);
    setIssuing(false); issuingRequest.current = undefined;
  }
  const map = useMap();
  const manager = !!buildingId && permits(profile, 'BuildingManager', buildingId);
  const reader = !!buildingId && readsBuilding(profile, buildingId);
  const resident = !!buildingId && permits(profile, 'Resident', buildingId);
  const settings = useLoad(() => manager ? read(api, `/buildings/${buildingId}/billing-settings`) : Promise.resolve(undefined),
    [api, buildingId, manager, revision]);
  const catalog = useLoad(() => manager ? read(api, '/settings/catalog') : Promise.resolve([]), [api, manager, revision]);
  const utilities = catalog.data?.filter(c => c.kind === 'UtilityType' && c.enabled);
  const [filterAttempt, setFilterAttempt] = useState(0);
  const filterOptions = useLoad(() => read(api, withBuilding('/billing/filter-options', buildingId)),
    [api, buildingId, revision, filterAttempt]);
  const filterOptionsUnavailable = filterOptions.loading || !!filterOptions.error;
  const utilityOptions = (values: string[]) => values.map(value => ({ value, label: value }));
  const label = (id: string) => map.data?.units.find(u => u.id === id)?.number ||
    (buildingId && map.loading ? 'Loading unit name...' : 'Unit name unavailable');
  function open(event: React.MouseEvent<HTMLButtonElement>, value: typeof dialog) {
    opener.current = event.currentTarget; setDialog(value);
  }
  const canIssue = !!preview?.length && !!issueBody && !issued;
  async function issue() {
    if (!manager || !canIssue || issuingRequest.current) return;
    if (!window.confirm('Issue these statements? Financial contents cannot be edited after issuance.')) return;
    const request = Symbol();
    issuingRequest.current = request; setIssuing(true); setError(undefined);
    try {
      await post(api, '/billing-runs', issueBody!);
      current(() => { setIssued(true); refresh(); });
    } catch (reason) {
      current(() => setError(reason));
    } finally {
      if (issuingRequest.current === request) issuingRequest.current = undefined;
      current(() => setIssuing(false));
    }
  }
  const previewItems = preview?.filter(item =>
    `${label(item.unitId)} ${item.dueDate} ${amount(item.total)} ${item.lines.map(line => `${line.description} ${amount(line.amount)}`).join(' ')}`
      .toLocaleLowerCase().includes(previewSearch.trim().toLocaleLowerCase()));
  return <><h1>Billing & utilities</h1><p>All charges and balances are calculated by the backend. Payments here are simulations, not bank transactions.</p>
    <div className="billing-toolbar" role="toolbar" aria-label="Billing actions">
      {manager && <>
        <button aria-haspopup="dialog" disabled={issuing} onClick={event => open(event, 'terms')}>Update payment terms</button>
        <button aria-haspopup="dialog" disabled={issuing} onClick={event => open(event, 'period')}>Issue billing period</button>
        <button aria-haspopup="dialog" disabled={!preview || issuing} onClick={event => open(event, 'preview')}>Review preview</button>
        <button className="primary" disabled={!canIssue || issuing} onClick={issue}>
          {issuing ? 'Issuing...' : issued ? 'Statements issued' : 'Issue statements'}</button>
        <button aria-haspopup="dialog" onClick={event => open(event, 'meter')}>Add meter</button>
        <button aria-haspopup="dialog" onClick={event => open(event, 'tariff')}>Add utility tariff</button>
      </>}
      <div className="billing-shortcuts" role="group" aria-label="Billing page shortcuts">
        <a href="#billing-statements">Statements</a>
        <a href="#billing-meters">Meters</a>
        {reader && <><a href="#billing-tariffs">Tariff history</a><a href="#billing-runs">Billing runs</a></>}
      </div>
    </div>
    {manager && preview && <p role="status">{issued ? 'Statements issued. The preview is retained for reference.'
      : 'Preview ready. Review it or issue it using the toolbar.'}</p>}
    {dialog !== 'preview' && <ErrorMessage error={error} />}
    <ErrorMessage error={map.error} />
    <ErrorMessage error={filterOptions.error} />
    {filterOptions.loading && <p role="status">Loading billing filter options...</p>}
    {!!filterOptions.error && <button onClick={() => setFilterAttempt(value => value + 1)}>Retry billing filter options</button>}
    {filterOptions.data && !filterOptions.data.units.length && !filterOptions.data.meterUtilities.length &&
      !filterOptions.data.tariffUtilities.length && <p>No additional billing filter options available.</p>}
    {manager && <>
      <ErrorMessage error={catalog.error} />
      {catalog.loading && <p role="status">Loading utility types...</p>}
      {utilities?.length === 0 && <p>No enabled utility types configured.</p>}
    </>}
    <section className="billing-module" id="billing-statements" aria-labelledby="billing-statements-title">
    <h2 id="billing-statements-title">Statements</h2>
    <ServerRecords key={buildingId} title="Statements" api={api} revision={revision} path={withBuilding('/statements', buildingId)}
      dateFilter="Statement issue date (UTC)"
      sorts={[{ value: 'id', label: 'Statement ID' }, { value: 'newest', label: 'Newest' }, { value: 'oldest', label: 'Oldest' },
        { value: 'balance', label: 'Lowest balance' }, { value: 'balance-desc', label: 'Highest balance' }]}
      facets={[{ name: 'status', options: utilityOptions(['Issued', 'Overdue']) },
        { name: 'unit', parameter: 'unitId', disabled: filterOptionsUnavailable,
          options: filterOptions.data?.units.map(unit => ({ value: unit.id, label: unit.number })) ?? [] }]}
      columns={['Unit', 'Issue date (UTC)', 'Adjusted statement total', 'Outstanding balance', 'Status', 'Details']}>
      {s => <><td>{label(s.unitId)}</td><td>{billingDate(s.issuedAt)}</td><td>{amount(s.total + s.adjustmentTotal)}</td>
        <td>{amount(s.balance)}{s.balance < 0 && ' (credit)'}</td><td>{s.overdue ? 'Overdue' : 'Issued'}</td>
        <td><button aria-haspopup="dialog" onClick={event => { setStatementId(s.id); open(event, 'statement'); }}>View statement</button></td></>}
    </ServerRecords>
    </section>
    {dialog === 'statement' && statementId && <BillingDialog title="View statement" opener={opener}
      busy={formPending} onClose={() => setDialog(undefined)} closeLabel="Close statement">
      <StatementView id={statementId} key={statementId} onPendingChange={pendingChanged} />
    </BillingDialog>}
    {manager && <>
      {dialog === 'terms' && <BillingDialog title="Payment terms" opener={opener} busy={formPending}
        onClose={() => setDialog(undefined)} closeLabel="Close payment terms">
      <ErrorMessage error={settings.error} />
      {settings.loading && <p role="status">Loading payment terms...</p>}
      {!!settings.error && <button onClick={refresh}>Retry loading payment terms</button>}
      {settings.data && <ActionForm key={`${buildingId}-${settings.data.version}`} title="Update payment terms"
        onPendingChange={pendingChanged}
        onSuccess={() => current(() => { setPreview(undefined); setIssueBody(undefined); setDialog(undefined); refresh(); })}
        onSubmit={f => put(api, `/buildings/${buildingId}/billing-settings`,
          { dueDays: number(f, 'dueDays'), version: settings.data!.version })}>
        <Field label="Days after issue" errorKey="dueDays"><input name="dueDays" type="number" min="0" step="1" max="2147483647"
          defaultValue={settings.data.dueDays} required /></Field>
      </ActionForm>}
      </BillingDialog>}
      {dialog === 'period' && <BillingDialog title="Issue a billing period" opener={opener} busy={formPending}
        onClose={() => setDialog(undefined)} closeLabel="Close billing period">
      <p>The end date is exclusive. Every residential unit needs a lease covering the full period.
        Meters need readings at both boundaries. Review the preview before issuing immutable statements.</p>
      <div onChangeCapture={event => {
        const form = event.currentTarget.querySelector('form');
        if (form) setDraftBody(new FormData(form));
      }}>
      <ActionForm title="Calculate billing preview" submit="Preview charges" validate={validateBillingPeriod} onPendingChange={pendingChanged}
        onChange={() => { setPreview(undefined); setIssueBody(undefined); }} onSubmit={async f => {
        setPreview(undefined); setIssueBody(undefined);
        const allocation = text(f, 'allocation');
        if (allocation !== 'Equal' && allocation !== 'FloorArea') throw new Error('Select a valid shared cost allocation.');
        const body: BillingInput = { buildingId, from: text(f, 'from'), until: text(f, 'until'), dueDate: optional(f, 'due'),
          sharedCost: number(f, 'cost'), allocation,
          expenses: expenses.map(id => ({ name: text(f, `expenseName${id}`), amount: number(f, `expenseAmount${id}`) })) };
        setDraftBody(f);
        const value = await post(api, '/billing-runs/preview', body);
        if (scope.current !== currentScope) return value;
        setIssueBody({ ...body, expectedFingerprints: value.map(p => p.fingerprint) }); setPreview(value); setIssued(false);
        setPreviewSearch(''); setError(undefined); setDialog('preview');
        return value;
      }}>
        <Field label="Period starts"><input type="date" name="from" defaultValue={draftValue('from')} required /></Field>
        <Field label="Period ends (exclusive)"><input type="date" name="until" max={today()} defaultValue={draftValue('until')} required /></Field>
        <Field label="Payment due date (optional override)" errorKey="dueDate"><input type="date" name="due" defaultValue={draftValue('due')} /></Field>
        <p>Leave the date empty to use this building&apos;s payment terms. The preview shows the resolved due date.</p>
        <Field label="Shared costs" errorKey="sharedCost"><input type="number" name="cost" min="0" max="100000000" step="0.01" required defaultValue={draftValue('cost', '0')} /></Field>
        {expenses.map((id, index) => <fieldset key={id}><legend>Additional common expense {index + 1}</legend>
          <Field label={`Expense ${index + 1} name`} errorKey={`expenses[${index}].name`}><input name={`expenseName${id}`} defaultValue={draftValue(`expenseName${id}`)} maxLength={120} required /></Field>
          <Field label={`Expense ${index + 1} amount`} errorKey={`expenses[${index}].amount`}>
            <input name={`expenseAmount${id}`} defaultValue={draftValue(`expenseAmount${id}`)} type="number" min="0" max="100000000" step="0.01" required /></Field>
          <button type="button" onClick={() => { setExpenses(items => items.filter(item => item !== id)); setPreview(undefined); setIssueBody(undefined); }}>
            Remove expense {index + 1}</button>
        </fieldset>)}
        <button type="button" disabled={expenses.length >= 100} onClick={() => {
          setExpenses(items => [...items, expenseSequence.current++]); setPreview(undefined); setIssueBody(undefined);
        }}>Add common expense</button>
        <Field label="Shared allocation"><select name="allocation" defaultValue={draftValue('allocation', 'Equal')}><option value="Equal">Equal per unit</option><option value="FloorArea">By floor area</option></select></Field>
      </ActionForm>
      </div>
      </BillingDialog>}
      {dialog === 'preview' && preview && issueBody && <BillingDialog title={issued ? 'Issued billing preview' : 'Preview (not yet issued)'}
        opener={opener} onClose={() => setDialog(undefined)} closeLabel="Minimize preview" busy={issuing} wide>
        <p>{issueBody.from} to {issueBody.until} (exclusive) · {preview.length} statements · Total {amount(preview.reduce((sum, item) => sum + item.total, 0))}</p>
        <Field label="Search preview details"><input type="search" value={previewSearch} maxLength={200}
          placeholder="Unit, charge, amount or due date" onChange={event => setPreviewSearch(event.target.value)} /></Field>
        <div className="billing-preview-scroll" role="region" aria-label="Preview details" tabIndex={0}>
        {previewItems?.length === 0 && <p>No matching statements. Clear the search to see all details.</p>}
        {previewItems?.map(p => <article key={p.unitId}><details open>
          <summary>Unit {label(p.unitId)} · {amount(p.total)}</summary><p>Payment due: {p.dueDate}</p>
          <ul>{p.lines.map((l, i) => <li key={i}>{l.description}: {amount(l.amount)}</li>)}</ul></details></article>)}
        </div>
        <ErrorMessage error={error} />
        <div className="billing-preview-actions">
        <button type="button" disabled={issuing} onClick={() => setDialog('period')}>Edit billing inputs</button>
        <button className="primary" disabled={!canIssue || issuing} onClick={issue}>
          {issuing ? 'Issuing...' : issued ? 'Statements issued' : 'Confirm and issue statements'}</button>
        </div>
        <p className="muted">If issuance times out, retry this same preview. The API deduplicates the building and period.</p>
      </BillingDialog>}
    </>}
    {(reader || resident) && <>
      <section className="billing-module" id="billing-meters" aria-labelledby="billing-meters-title">
      <h2 id="billing-meters-title">Meters</h2>
      <ServerRecords key={buildingId} title="Meters" api={api} revision={revision} path={`/meters?buildingId=${buildingId}`}
        dateFilter="Meter installation date"
        sorts={[{ value: 'serial', label: 'Serial number' }, { value: 'serial-desc', label: 'Serial number descending' },
          { value: 'newest', label: 'Newest installation' }, { value: 'oldest', label: 'Oldest installation' }]}
        facets={[{ name: 'state', options: utilityOptions(['Active', 'Retired']) },
          { name: 'utility', disabled: filterOptionsUnavailable, options: utilityOptions(filterOptions.data?.meterUtilities ?? []) }]}
        columns={['Serial', 'Utility', 'Measure', 'Installed', 'Scope', 'State', 'Actions']}>
        {m => <><td>{m.serialNumber}</td><td>{m.utility}</td><td>{m.unitOfMeasure || 'Unknown'}</td><td>{m.installedOn || 'Unknown'}</td><td>{m.unitId ? `Unit ${label(m.unitId)}` : 'Shared building meter'}</td>
          <td>{m.retiredOn ? `Retired ${m.retiredOn}` : 'Active'}</td>
          <td><button aria-haspopup="dialog" onClick={event => {
            readingOpener.current = event.currentTarget; setReadingDialog({ meter: m, mode: 'view' });
          }} aria-label="View readings">View</button>
            {(manager || resident) && <button aria-haspopup="dialog" onClick={event => {
              readingOpener.current = event.currentTarget; setReadingDialog({ meter: m, mode: 'record' });
            }} aria-label="Record reading">Record</button>}
            {manager && <button aria-haspopup="dialog" aria-label={`Manage meter ${m.serialNumber}`} onClick={event => {
              setEditingMeter(m); open(event, 'edit-meter');
            }}>Manage meter</button>}</td></>}
      </ServerRecords>
      </section>
      {manager && editingMeter && dialog === 'edit-meter' && <BillingDialog title="Manage meter" opener={opener} busy={formPending}
        onClose={() => setDialog(undefined)} closeLabel="Close meter changes">
        <ActionForm key={`${editingMeter.id}-${editingMeter.version}`} title={`Edit meter ${editingMeter.serialNumber}`} onPendingChange={pendingChanged}
        onSuccess={() => current(() => { setEditingMeter(undefined); setDialog(undefined); setPreview(undefined); setIssueBody(undefined); refresh(); })}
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
        <button type="button" onClick={() => { setEditingMeter(undefined); setDialog(undefined); }}>Cancel meter changes</button>
      </ActionForm></BillingDialog>}
      {readingDialog && (readingDialog.mode === 'view' || manager || resident) &&
        <MeterReadingsDialog key={`${readingDialog.meter.id}-${readingDialog.mode}`} meter={readingDialog.meter}
          mode={readingDialog.mode} opener={readingOpener} onClose={() => setReadingDialog(undefined)}
          onRecorded={() => current(() => { setPreview(undefined); setIssueBody(undefined); })} />}
      {manager && dialog === 'meter' && <BillingDialog title="Add meter" opener={opener} busy={formPending}
        onClose={() => setDialog(undefined)} closeLabel="Close new meter">
        <ActionForm title="Add meter" onPendingChange={pendingChanged}
          onSuccess={() => current(() => { setPreview(undefined); setIssueBody(undefined); setDialog(undefined); refresh(); })} onSubmit={f => post(api, '/meters', {
          buildingId, unitId: optional(f, 'unit'), serialNumber: text(f, 'serial'), utility: text(f, 'utility'),
          unitOfMeasure: text(f, 'measure'), installedOn: text(f, 'installed'),
        })}>
          <Field label="Serial number" errorKey="serialNumber"><input name="serial" required maxLength={60} /></Field>
          <Field label="Utility"><select name="utility" required><option value="">Choose utility</option>
            {utilities?.map(u => <option key={u.id} value={u.name}>{u.name}</option>)}</select></Field>
          <Field label="Meter scope" errorKey="unitId"><select name="unit"><option value="">Shared building meter</option><UnitOptions includeShared={false} /></select></Field>
          <Field label="Unit of measure" errorKey="unitOfMeasure"><input name="measure" placeholder="For example, m3 or kWh" maxLength={20} required /></Field>
          <Field label="Installed on" errorKey="installedOn"><input name="installed" type="date" max={today()} required /></Field>
        </ActionForm></BillingDialog>}
      {manager && dialog === 'tariff' && <BillingDialog title="Add utility tariff" opener={opener} busy={formPending}
        onClose={() => setDialog(undefined)} closeLabel="Close new tariff">
        <ActionForm title="Add utility tariff" onPendingChange={pendingChanged}
          onSuccess={() => current(() => { setPreview(undefined); setIssueBody(undefined); setDialog(undefined); refresh(); })} onSubmit={f => post(api, '/tariffs', {
          buildingId, utility: text(f, 'utility'), effectiveFrom: text(f, 'from'), rate: number(f, 'rate'),
        })}>
          <Field label="Tariff utility"><select name="utility" required><option value="">Choose utility</option>
            {utilities?.map(u => <option key={u.id} value={u.name}>{u.name}</option>)}</select></Field>
          <Field label="Effective from" errorKey="effectiveFrom"><input name="from" type="date" required /></Field>
          <Field label="Rate per unit"><input name="rate" type="number" min="0" max="1000000" step="0.0001" required /></Field>
        </ActionForm></BillingDialog>}
      {reader && <section className="billing-module" id="billing-tariffs" aria-labelledby="billing-tariffs-title">
        <h2 id="billing-tariffs-title">Tariff history</h2>
        <ServerRecords key={buildingId} title="Tariff history" api={api} revision={revision} path={`/tariffs?buildingId=${buildingId}`}
          dateFilter="Tariff effective date"
          sorts={[{ value: 'newest', label: 'Newest effective date' }, { value: 'oldest', label: 'Oldest effective date' },
            { value: 'rate', label: 'Lowest rate' }, { value: 'rate-desc', label: 'Highest rate' }]}
          facets={[{ name: 'utility', disabled: filterOptionsUnavailable, options: utilityOptions(filterOptions.data?.tariffUtilities ?? []) }]}
          columns={['Utility', 'Effective from', 'Rate']}>
        {t => <><td>{t.utility}</td><td>{t.effectiveFrom}</td><td>{t.rate}</td></>}
      </ServerRecords></section>}
    </>}
    {reader && <section className="billing-module" id="billing-runs" aria-labelledby="billing-runs-title">
      <h2 id="billing-runs-title">Billing runs and common expenses</h2>
      <ServerRecords key={buildingId} title="Billing runs" api={api} revision={revision} path={`/billing-runs?buildingId=${buildingId}`}
        dateFilter="Billing run issue date (UTC)"
        sorts={[{ value: 'newest', label: 'Newest' }, { value: 'oldest', label: 'Oldest' },
          { value: 'cost', label: 'Lowest cost' }, { value: 'cost-desc', label: 'Highest cost' }]}
        facets={[{ name: 'allocation', options: utilityOptions(['Equal', 'FloorArea']) }]}
        columns={['From', 'Until', 'Common expenses', 'Allocation', 'Due']}>
        {r => <><td>{r.from}</td><td>{r.until}</td><td>{amount(r.sharedCost)}</td><td>{r.allocation}</td><td>{r.dueDate}</td></>}
      </ServerRecords></section>}
  </>;
}

export function StatementView({ id, onPendingChange }: { id: string; onPendingChange?: (pending: boolean) => void }) {
  const { api, revision, refresh, profile, buildingId } = useApplication();
  const detail = useLoad(() => read(api, `/statements/${id}`), [api, id, revision]);
  const attempt = useRef<{ input: string; key: string } | undefined>(undefined);
  const adjustmentAttempt = useRef<{ input: string; key: string } | undefined>(undefined);
  const pendingActions = useRef(0);
  function pendingChanged(pending: boolean) {
    pendingActions.current += pending ? 1 : -1;
    onPendingChange?.(pendingActions.current > 0);
  }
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
    {manager && <ActionForm title="Add statement adjustment" onPendingChange={pendingChanged} onSubmit={async f => {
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
      <ActionForm title="Record simulated payment" submit="Simulate payment" onPendingChange={pendingChanged} onSubmit={async f => {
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
