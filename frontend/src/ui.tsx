import React, { FormEvent, useEffect, useState } from 'react';
import { ApiError } from './api';
import { Api } from './types';
import { readPage, remove, type PagedPath, type PageItem, type VersionedDeletePath } from './workspace-api';

export function ErrorMessage({ error }: { error: unknown }) {
  if (!error) return null;
  return <div className="notice error" role="alert">
    {error instanceof Error ? error.message : 'An unexpected error occurred.'}
    {error instanceof ApiError && error.traceId && <details><summary>Technical details</summary><small>Reference: {error.traceId}</small></details>}
  </div>;
}

function sameResource(left: React.DependencyList, right: React.DependencyList) {
  return left.length === right.length && left.every((value, index) => Object.is(value, right[index]));
}

export function useLoad<T>(load: () => Promise<T>, dependencies: React.DependencyList, retainWhileRefreshing = false) {
  const [state, setState] = useState<{
    dependencies: React.DependencyList; data?: T; error?: unknown; loading: boolean;
  }>({ dependencies, loading: true });
  let result = state;
  if (!sameResource(state.dependencies, dependencies)) {
    result = { dependencies, loading: true, data: retainWhileRefreshing ? state.data : undefined };
    setState(result);
  }

  useEffect(() => {
    let active = true;
    function settle(response: { data?: T; error?: unknown }) {
      if (active) setState(current => sameResource(current.dependencies, dependencies) ?
        { dependencies, loading: false, ...response } : current);
    }
    load().then(data => settle({ data }), error => settle({ error }));
    return () => { active = false; };
    // Callers supply the complete resource identity and mutation revision.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, dependencies);
  return { data: result.data, error: result.error, loading: result.loading };
}

export function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return <label className="field"><span>{label}</span>{children}</label>;
}

export function ActionForm<T>({ title, children, onSubmit, submit = 'Save', onSuccess, onChange, destructive = false }: {
  title: string; children: React.ReactNode; onSubmit: (data: FormData) => Promise<T>;
  submit?: string; onSuccess?: (value: T) => void; onChange?: () => void; destructive?: boolean;
}) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>();
  const [saved, setSaved] = useState(false);
  async function send(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = new FormData(event.currentTarget);
    setBusy(true); setError(undefined); setSaved(false);
    try { const result = await onSubmit(data); setSaved(true); onSuccess?.(result); }
    catch (reason) { setError(reason); }
    finally { setBusy(false); }
  }
  return <section className="card"><h3>{title}</h3><form onSubmit={send} aria-label={title} onChange={() => { setSaved(false); onChange?.(); }}>
    <fieldset disabled={busy}>{children}<button className={destructive ? 'danger' : 'primary'} type="submit">
      {busy ? 'Working...' : submit}</button></fieldset>
    <ErrorMessage error={error} />
    {saved && <p className="success" role="status">Completed successfully.</p>}
  </form></section>;
}

export function Collection<P extends PagedPath>({ api, path, revision, children, columns, pageSize = 25 }: {
  api: Api; path: P; revision: number; children: (item: PageItem<P>) => React.ReactNode;
  columns?: string[]; pageSize?: number;
}) {
  const [pagination, setPagination] = useState({ path, pageSize, page: 1 });
  const page = pagination.path === path && pagination.pageSize === pageSize ? pagination.page : 1;
  if (pagination.path !== path || pagination.pageSize !== pageSize) setPagination({ path, pageSize, page });
  const { data, error, loading } = useLoad(() => readPage(api, path, page, pageSize), [api, path, page, pageSize, revision]);
  return <section className="collection">
    <ErrorMessage error={error} />
    {loading && <p role="status">Loading...</p>}
    {data && <>
      {data.items.length === 0 ? <p className="empty">No records found.</p> :
        columns ? <div className="table-scroll"><table><thead><tr>{columns.map(c => <th key={c} scope="col">{c}</th>)}</tr></thead>
          <tbody>{data.items.map(item => <tr key={item.id}>{children(item)}</tr>)}</tbody></table></div> :
          <div className="cards">{data.items.map(item => <React.Fragment key={item.id}>{children(item)}</React.Fragment>)}</div>}
      <div className="pager">
        <button disabled={page <= 1} onClick={() => setPagination({ path, pageSize, page: page - 1 })}>Previous</button>
        <span>Page {page} · {data.total} records</span>
        <button disabled={page * data.pageSize >= data.total} onClick={() => setPagination({ path, pageSize, page: page + 1 })}>Next</button>
      </div>
    </>}
  </section>;
}

export function VersionedRemoval({ api, path, version, title, explanation, onSuccess, submit = 'Delete' }: {
  api: Api; path: VersionedDeletePath; version: string; title: string; explanation: string; onSuccess: () => void; submit?: string;
}) {
  return <ActionForm title={title} submit={submit} destructive onSuccess={onSuccess}
    onSubmit={() => remove(api, path, { version })}>
    <p>{explanation}</p>
    <Field label={`Confirm: ${title}`}><input type="checkbox" required /></Field>
  </ActionForm>;
}

export const text = (form: FormData, key: string) => String(form.get(key) || '');
export const number = (form: FormData, key: string) => Number(text(form, key));
export const optional = (form: FormData, key: string) => text(form, key) || null;
export const date = (value: string) => new Date(value).toLocaleString();
export const amount = (value: number) => value.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
export const today = () => new Date().toISOString().slice(0, 10);
