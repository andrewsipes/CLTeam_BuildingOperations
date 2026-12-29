import React, { useState } from 'react';
import type { Api } from './types';
import type { PagedPath, PageItem } from './workspace-api';
import { Collection, Field } from './ui';

type Option = { value: string; label: string };
export function ServerRecords<P extends PagedPath>({ api, path, revision, title, columns, facets = [], dateFilter, sorts, children }: {
  api: Api; path: P; revision: number; title: string; columns: string[];
  facets?: { name: string; parameter?: string; options: Option[]; disabled?: boolean }[];
  dateFilter?: string;
  sorts: Option[];
  children: (item: PageItem<P>) => React.ReactNode;
}) {
  const [scope, setScope] = useState({ api, path });
  const [search, setSearch] = useState('');
  const [filters, setFilters] = useState<Record<string, string>>({});
  const [from, setFrom] = useState('');
  const [until, setUntil] = useState('');
  const [sort, setSort] = useState(sorts[0].value);
  const [pageSize, setPageSize] = useState(25);
  if (scope.api !== api || scope.path !== path) {
    setScope({ api, path }); setSearch(''); setFilters({}); setFrom(''); setUntil('');
    setSort(sorts[0].value); setPageSize(25);
  }
  const invalidRange = !!from && !!until && from > until;
  const parameters = new URLSearchParams({ sort });
  if (search.trim()) parameters.set('search', search.trim());
  for (const facet of facets) {
    if (filters[facet.name]) parameters.set(facet.parameter || facet.name, filters[facet.name]);
  }
  if (from) parameters.set('from', from);
  if (until) parameters.set('until', until);
  const filtered = !!search || !!from || !!until || Object.values(filters).some(Boolean);
  return <div className="billing-records">
    <div className="billing-filters" role="group" aria-label={`${title} filters`}>
      <Field label={`Search ${title.toLowerCase()}`}><input type="search" value={search} maxLength={200}
        placeholder="Search all accessible records" onChange={event => setSearch(event.target.value)} /></Field>
      {facets.map(facet => <Field key={facet.name} label={`Filter ${title.toLowerCase()} by ${facet.name}`}>
        <select value={filters[facet.name] || ''} disabled={facet.disabled}
          onChange={event => setFilters(previous => ({ ...previous, [facet.name]: event.target.value }))}>
          <option value="">All</option>
          {facet.options.map(option => <option key={option.value} value={option.value}>{option.label}</option>)}
        </select>
      </Field>)}
      {dateFilter && <>
        <Field label={`${title} from date`}><input type="date" value={from} aria-invalid={invalidRange || undefined}
          onChange={event => setFrom(event.target.value)} /></Field>
        <Field label={`${title} to date`}><input type="date" value={until} aria-invalid={invalidRange || undefined}
          onChange={event => setUntil(event.target.value)} /></Field>
      </>}
      <Field label={`Sort ${title.toLowerCase()}`}><select value={sort} onChange={event => setSort(event.target.value)}>
        {sorts.map(option => <option key={option.value} value={option.value}>{option.label}</option>)}
      </select></Field>
      <Field label={`Rows per page for ${title.toLowerCase()}`}><select value={pageSize} onChange={event => setPageSize(Number(event.target.value))}>
        {[25, 50, 100].map(size => <option key={size} value={size}>{size}</option>)}
      </select></Field>
      <button type="button" disabled={!filtered} onClick={() => { setSearch(''); setFilters({}); setFrom(''); setUntil(''); }}>
        Clear {title.toLowerCase()} filters</button>
    </div>
    {dateFilter && <p className="muted">{dateFilter}; both date limits are inclusive. Undated historical records match only when no date limits are set.</p>}
    {invalidRange ? <p role="alert">From date must be on or before To date.</p> :
      <Collection api={api} path={path} query={parameters.toString()} revision={revision} columns={columns} pageSize={pageSize}
        accessiblePaging retainOnRefresh label={title} emptyMessage={filtered ? 'No matching records. Clear the filters to see all records.' : 'No records found.'}>
        {children}
      </Collection>}
  </div>;
}
