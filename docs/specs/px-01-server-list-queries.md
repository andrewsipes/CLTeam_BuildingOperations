# PX-01: server-side list queries

- Requirement: [PX-01 #195](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/195).
- Author: Copilot-assisted draft. Ryan approved the bounded implementation
  and scoped billing-filter metadata, and explicitly authorized versioning this
  spec before code changes on 2026-12-29.
- Baselines: Preview `cb59526e566ab34e4485ee6d373540dd486b9d07`;
  Main `ff238f44d617d909114a0ce756c59c028f24e952`.
- Status: implemented, integrated with refreshed Preview and locally verified;
  human review and hosted acceptance remain pending. No issue closure is authorized.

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

At the approved baseline, open BE-C01 PR #368 owned seven separate files, including its module guard,
root README/AGENTS, spec index and ApiContractTests. Do not edit them.
Then-open M3-07 PR #376 changed PermissionTests and the M3 spec; use separate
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

## Implementation and verification record (2026-12-29)

The backend applies authorized SQL predicates, stable ordering, counts and
bounded pages for the six collections above. The frontend uses server pages
for the four billing tables, inventory and contact choices; complete map and
form-choice reads and local reading-history filters remain deliberate exceptions.
Same-query mutation refresh retains rows to preserve dialog-opener focus;
changed queries or account/building scope discard old rows.

The agent ran the following checks. These are agent verification results,
not claims of Ryan's manual testing or human approval.

| Command | Result |
|---|---|
| `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~Px01'` | 14/14 SQL-backed tests passed, including validation, date boundaries, scoped metadata and financial-aggregate isolation. |
| `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~Px01\|FullyQualifiedName~Statement\|FullyQualifiedName~Meter\|FullyQualifiedName~Directory\|FullyQualifiedName~AuditViewer\|FullyQualifiedName~ListFilters'` | 53/53 SQL-backed regressions passed before the final additional PX-01 validation case; includes 13 of the PX-01 cases. Counts overlap and must not be added together. |
| From `frontend`: `npm test -- --maxWorkers=2 --reporter=dot` with process-only `NODE_OPTIONS=--no-experimental-webstorage` | 328/328 passed. |
| From `frontend`: `npm run lint`, `npm run format:check`, `npm run typecheck`, `npm run api:check` | Passed. |
| From `frontend`: `npm run test:server` | 13/13 passed. |
| From `frontend`: `npm run build` | Passed. |
| `node --test scripts\api-conventions.test.mjs` | 42/42 passed. |
| `node scripts\check-api-conventions.mjs --base origin/preview --report artifacts\api-conventions.md` | Passed; 137 operations, 33 retained legacy success-schema gaps, zero compatibility failures. These gaps remain incomplete documentation coverage. |
| From `frontend`: `npm run test:e2e -- list-queries.spec.ts data-view-states.spec.ts --reporter=line` | 8/8 passed against the current production frontend on localhost:3315 with `PX01_BASE_URL`/`PX02_BASE_URL` and both browser channels set to `msedge`. |

Browser evidence uses synthetic intercepted API responses. It verifies bounded
requests, paging/search/sort/page-size/reset, changed building scope, independent
loading/error/retry/empty/populated states, complete map geometry, paged contacts,
and mobile table focus/overflow. The agent inspected desktop populated/error
and mobile screenshots. This does not establish a deployed end-to-end flow,
manual screen-reader acceptance or production-scale SQL performance.
An initial browser selector incorrectly used exact label text for a select
whose label also contained option text; using the combobox's accessible name
resolved that test failure. No runtime workaround was added for it.

Local frontend verification used host Node 26.13.0/npm 11.20.0, rather than the
documented Node 24.23.0 development/container runtime. Node 26's WebStorage
default conflicted with jsdom; the process-only flag above enabled the full
test run. CI's Node 24.22.3 and the offline helper's npm 11.19.1 retain their
existing roles and pins. No runtime/dependency pin changed. A supported
Node 24 execution was initially pending; the subsequent container verification
below supplies it. Hosted verification remains pending.
SQL checks used the repository's isolated pinned SDK/SQL runner.

Final target inspection refreshed Preview to
`496184904985bcbadc0da6f21ea0e7a6059d8ed9`; Main remains
`ff238f44d617d909114a0ce756c59c028f24e952`.
M3-07 #376 and BE-C01 #368 have merged since the approved baseline.
Their lease access requirements, controller-only API contract, Proposed ADR 001
and explicit module-import policy were reviewed. PX-01 retains existing lease
authorization and introduces no cross-module import or controller invocation.
No open Preview PR remained at inspection.

After Ryan explicitly authorized committing, integrating, verifying, pushing
and opening a Preview PR, the implementation was committed as `91aa621` and
Preview was merged as `36f48aaf9aa4932822e8e187a184b05def315831`.
Main was compared, not merged. The integrated run passed **81/81** tests:

```powershell
.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~Px01|FullyQualifiedName~ModuleBoundary|FullyQualifiedName~ApiContract|FullyQualifiedName~M307|FullyQualifiedName~Statement|FullyQualifiedName~Meter|FullyQualifiedName~Directory|FullyQualifiedName~AuditViewer|FullyQualifiedName~ListFilters'
```

This includes the newly merged module dependency guard, controller-only
business-endpoint checks in three environments, dated lease-membership access
regression, and current OpenAPI-generator equality. It overlaps the earlier
SQL runs rather than adding 81 distinct tests to those counts.
`.\scripts\Test-CSharpFormatting.ps1 -BaseRevision origin/preview` exited
successfully; the local workspace loader emitted warnings.

Supported-runtime verification then passed using the unchanged pinned
Node 24.23.0 Alpine image, whose actual bundled npm reports **11.21.3**.
The host npm, CI Node and offline-helper npm versions above have distinct roles;
no claim is made that their bundled npm versions match.

```powershell
docker build --target build --tag px01-verification-2b454b7b --file frontend\Dockerfile --progress plain frontend
docker run --rm --name px01-node24-tests-2b454b7b --network none --cpus 2 --memory 3g --entrypoint sh px01-verification-2b454b7b -c 'node --version && npm --version && npm test -- --maxWorkers=2 --reporter=dot && npm run test:server'
```

The current-source container production build passed. Its full component
suite passed **328/328**, and server tests passed **13/13**, without the
Node 26 WebStorage flag. This supplements rather than relabels the earlier
host-runtime/browser results. No container was deployed.

Synthetic visual evidence is retained with the change:
[desktop populated controls](../images/px-01-billing-populated.png),
[explicit error/retry](../images/px-01-billing-error.png), and
[mobile focused scroll region](../images/px-01-billing-mobile.png).
