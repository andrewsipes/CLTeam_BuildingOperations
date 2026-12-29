# PX-01: server-side list queries

- Requirement: [PX-01 #195](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/195).
- Author: Copilot-assisted draft. Ryan approved the bounded implementation
  and scoped billing-filter metadata, and explicitly authorized versioning this
  spec before code changes on 2026-12-29.
- Baselines: Preview `cb59526e566ab34e4485ee6d373540dd486b9d07`;
  Main `ff238f44d617d909114a0ce756c59c028f24e952`.
- Status: implementation and verification pending; no issue closure authorized.

## Problem and users

Property staff need searchable inventory and administrators need a bounded
contact directory. Billing readers need to search and filter the full
authorized collection without first downloading every financial or meter row.
The current UI aggregates pages for these workflows. Existing work-order and
audit lists already apply server predicates, stable ordering and pagination.

## Existing behavior and agreed scope

PX-02 #196 / PR #373 is merged, ending the earlier pause. Extend units, people,
statements, meters, tariffs and billing runs; preserve existing work-order/audit
queries and regression behavior. Reuse typed reads, `Queries.PageAsync`,
`Collection`, safe MVC/central errors and the account-scoped workspace cache.

Preserve complete map geometry, status overlays and form-choice reads.
Reading-history dialogs retain their existing contract and local filters;
this is an explicit scope boundary, not a claim that every collection has
been migrated. No router, write workflow, payment/credit rule, persistence
technology, index or dependency change is planned.

Open BE-C01 PR #368 owns seven separate files, including its module guard,
root README/AGENTS, spec index and ApiContractTests. Do not edit them.
Open M3-07 PR #376 changes PermissionTests and the M3 spec; use separate
query regression tests rather than overlapping those files. Applicable closed/
Done FE-C04 #90, BE-C05 #101, PX-02 #196 and DB-C05 #112 remain binding.
Applicable M2/M5 specs, Proposed ADR 006, API conventions, model/dictionary,
index rationale, rendering strategy and SEC-01 must stay synchronized.

## API contract

All additions are optional query parameters. Preserve existing defaults,
authorization, page envelope `{items,pageNumber,pageSize,total}` and
`page=1,pageSize=25`, maximum 100, overflow rejection. SQL applies scope,
then filters, stable ordering with ID tie-break, Skip/Take and filtered count.
Empty matches remain a successful empty page, not access denial.

| GET collection | Search/filter additions | Sort values (first is existing default) |
|---|---|---|
| `/buildings/{id}/units` | `search` (200), `floorId`, `isCommonSpace`; retain `includeArchived` | `number`, `number-desc`, `area`, `area-desc` |
| `/people` | retain `q` (254) and additive `group` semantics | `name`, `name-desc`, `email` |
| `/meters` | `search` (200), exact `utility` (30), `state=Active/Retired`, inclusive installation `from/until` | `serial`, `serial-desc`, `newest`, `oldest` |
| `/tariffs` | `search` (200), exact `utility` (30), inclusive effective `from/until` | `newest`, `oldest`, `rate`, `rate-desc` |
| `/billing-runs` | `search` (200), `allocation`, inclusive UTC issuance `from/until` | `newest`, `oldest`, `cost`, `cost-desc` |
| `/statements` | `search` (200), `unitId`, `status=Issued/Overdue`, inclusive UTC issuance `from/until` | `id`, `newest`, `oldest`, `balance`, `balance-desc` |

Search trims surrounding whitespace and covers documented metadata: unit
number/type; person name/contact/username; meter serial/utility/measure/unit;
tariff utility/date/rate; run allocation/period/due date/cost; statement unit,
issue date/adjusted amount/balance. Exact ISO dates and decimal amounts are
recognized where applicable. SQL collation owns text comparison; no browser
locale, full-text, fuzzy matching or complete concatenated-row search is promised.
Statement status remains the historical Overdue marker, not a new live debt flag.

Dates are ISO calendar dates. UTC issuance ranges use midnight UTC and an
exclusive next-day bound for inclusive To; handle DateOnly.MaxValue without
overflow. Unknown retained dates match only without date bounds. Reversed
bounds return correlated 422 `invalid_date_range`. Binding, length, enum and
sort validation use existing MVC safe 400 errors; invalid pagination remains
400 `invalid_pagination`. No new ETag/idempotency header is added.

`GET /billing/filter-options?buildingId=...` returns typed distinct
`units:[{id,number}]`, `meterUtilities:[]`, `tariffUtilities:[]`.
Statement-unit options come only from the caller's authorized statements,
including readable historical units. Meter utilities use the same readable
meter scope as the list; tariffs require existing building-reader access.
No financial rows, contact details, receipt references or photo bytes are
included. Global statement scope may omit buildingId; other choices are
empty without a selected building. This is metadata, not client-side filtering
or permission inferred from a dropdown.

## UI and state contract

- Table/search/filter/sort/page-size changes request only the selected server
  page, not all pages followed by a local slice. The UI defaults to 25 and
  offers bounded sizes up to 100. Counts use the filtered server total.
- Search/filter/sort/page-size/building changes reset page 1. Scope/account
  changes discard prior data and choices. Late responses cannot overwrite
  current scope. An emptied last page after mutation recovers to a valid page.
- Each dataset retains loading, empty, explicit error/retry and populated
  states. A failed next page is never described as an empty/full dataset.
  Query changes do not leave previous-query rows under new filter labels.
- Keep billing dropdowns through the separate scoped metadata read, including
  its loading/error/retry feedback. Options do not depend on the current page.
  Preserve inclusive date controls, reversed-range feedback, Clear, named
  scroll regions and existing row actions/dialogs.
- The properties map keeps its full geometry. Its inventory table is separately
  paged, with existing columns/status meaning. Contact groups keep distinct
  management/resident semantics and View/Edit actions while paging choices.

## Architecture and data impact

Filtering/sorting moves from browser aggregation to existing authorized SQL
read paths; document this in Proposed ADR 006 and rendering strategy without
accepting the ADR. No schema, relationship, ERD, column, normalization or
write/transaction/pooling change. Update model/access-pattern and dictionary/
index rationale for optional predicates and sorts; do not claim new measured
plans, universal index coverage or bounded database CPU merely from paging.
Substring search, aggregate balance sorts and alternate ordering can scan/sort.
Preserve dated DB-C05 plan evidence and document any new measured evidence
separately. Avoid speculative indexes without workload measurements.

Update API conventions, endpoint success metadata, OpenAPI snapshot and client
types together. Run ARC-08 against refreshed Preview and inspect all remaining
legacy gaps; do not reset its baseline or bypass compatibility diagnostics.
SEC-01 assessment must preserve server authorization and explain metadata
scope, account/building isolation and the unchanged storage/secret boundary.

## Acceptance tests and verification

Given more than one page, verify correct filtered totals and stable ordered
pages with no duplicates, including a match originally beyond page one.
Cover default compatibility, all sorts/filter combinations representative of
each resource, trimmed search, date boundaries/null/max/reversed dates,
invalid lengths/sorts/binding/page/size/overflow, foreign-building and
resident/technician/admin scope, metadata isolation and correlated safe errors.
Preserve existing credit/payment/audit/work-order and map/lease regressions.

Component tests verify query construction, no automatic page draining,
server-count use, reset/recovery, stale responses, independent states and
retry. Browser verification uses only synthetic fixtures: list controls,
bounded requests, Next/search/sort/reset and building switch; capture relevant
states and mobile/keyboard behavior for PR visual evidence.

Run focused isolated SQL tests, generated API/client checks, ARC-08 tests/report
and applicable frontend lint/format/type/test/server/build checks. Record actual
commands/results and limits; mocks/builds do not establish hosted acceptance.
The spec commit precedes implementation but does not establish Ryan's personal
AI-03 authorship or AI-04 journal progress.
