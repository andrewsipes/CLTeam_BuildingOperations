import React, { useState } from 'react';
import { all } from './context';
import type { Api } from './types';
import type { PagedPath, PageItem } from './workspace-api';
import { ErrorMessage, Field, useLoad } from './ui';

export function billingDate(value?: string | null): string {
  if (!value) return '';
  return value.length === 10 ? value : new Date(value).toISOString().slice(0, 10);
}

export function BillingRecords<P extends PagedPath>({ api, path, revision, title, columns, searchText, facets = [], dateFilter, children }: {
  api: Api; path: P; revision: number; title: string; columns: string[];
  searchText: (item: PageItem<P>) => string;
  facets?: { name: string; value: (item: PageItem<P>) => string }[];
  dateFilter?: { label: string; value: (item: PageItem<P>) => string | null | undefined };
  children: (item: PageItem<P>) => React.ReactNode;
}) {
  const [query, setQuery] = useState('');
  const [filters, setFilters] = useState<Record<string, string>>({});
  const [page, setPage] = useState(1);
  const [from, setFrom] = useState('');
  const [until, setUntil] = useState('');
  const [attempt, setAttempt] = useState(0);
  const { data, error, loading } = useLoad(() => all(api, path), [api, path, revision, attempt],
    ([oldApi, oldPath]) => oldApi === api && oldPath === path);
  const needle = query.trim().toLocaleLowerCase();
  const invalidRange = !!from && !!until && from > until;
  const filtered = invalidRange ? [] : data?.filter(item => {
    const day = dateFilter && (from || until) ? billingDate(dateFilter.value(item)) : '';
    return searchText(item).toLocaleLowerCase().includes(needle) &&
      facets.every(facet => !filters[facet.name] || facet.value(item) === filters[facet.name]) &&
      (!dateFilter || !from && !until || !!day && (!from || day >= from) && (!until || day <= until));
  }) ?? [];
  const pages = Math.max(1, Math.ceil(filtered.length / 25));
  const currentPage = Math.min(page, pages);
  return <div className="billing-records">
    <div className="billing-filters" role="group" aria-label={`${title} filters`}>
      <Field label={`Search ${title.toLowerCase()}`}><input type="search" value={query} maxLength={200}
        placeholder="Search all accessible records" onChange={event => { setQuery(event.target.value); setPage(1); }} /></Field>
      {facets.map(facet => <Field key={facet.name} label={`Filter ${title.toLowerCase()} by ${facet.name}`}>
        <select value={filters[facet.name] || ''} onChange={event => {
          setFilters(previous => ({ ...previous, [facet.name]: event.target.value })); setPage(1);
        }}>
          <option value="">All</option>
          {Array.from(new Set([...(data ?? []).map(facet.value), ...(filters[facet.name] ? [filters[facet.name]] : [])]))
            .filter(Boolean).sort().map(value => <option key={value} value={value}>{value}</option>)}
        </select>
      </Field>)}
      {dateFilter && <>
        <Field label={`${title} from date`}><input type="date" value={from} aria-invalid={invalidRange || undefined}
          onChange={event => { setFrom(event.target.value); setPage(1); }} /></Field>
        <Field label={`${title} to date`}><input type="date" value={until} aria-invalid={invalidRange || undefined}
          onChange={event => { setUntil(event.target.value); setPage(1); }} /></Field>
      </>}
      <button type="button" disabled={!query && !from && !until && !Object.values(filters).some(Boolean)}
        onClick={() => { setQuery(''); setFilters({}); setFrom(''); setUntil(''); setPage(1); }}>Clear {title.toLowerCase()} filters</button>
    </div>
    {dateFilter && <p className="muted">{dateFilter.label}; both date limits are inclusive. Undated historical records match only when no date limits are set.</p>}
    {invalidRange && <p role="alert">From date must be on or before To date.</p>}
    <ErrorMessage error={error} />
    {!!error && <button type="button" onClick={() => setAttempt(value => value + 1)}>Retry loading records</button>}
    {loading && <p role="status">Loading {title.toLowerCase()}...</p>}
    {data && !invalidRange && <>
      <p role="status">{filtered.length} of {data.length} records match.</p>
      <div className="table-scroll billing-records-scroll" role="region" aria-label={`${title} records`} tabIndex={0}>
        {data.length === 0 ? <p className="empty">No records found.</p> : filtered.length === 0
          ? <p className="empty">No matching records. Clear the filters to see all records.</p>
          : <table>
            <thead><tr>{columns.map(column => <th key={column} scope="col">{column}</th>)}</tr></thead>
            <tbody>{filtered.slice((currentPage - 1) * 25, currentPage * 25).map(item =>
              <tr key={item.id}>{children(item)}</tr>)}</tbody>
          </table>}
      </div>
      <div className="pager" role="group" aria-label={`${title} pages`}>
        <button type="button" disabled={currentPage <= 1} onClick={() => setPage(currentPage - 1)}>Previous</button>
        <span>Page {currentPage} of {pages} · {filtered.length} records</span>
        <button type="button" disabled={currentPage >= pages} onClick={() => setPage(currentPage + 1)}>Next</button>
      </div>
    </>}
  </div>;
}
