# Feature spec: M7 audit, dashboards, and reporting (retrospective)

- Requirements: [M7 (#15)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/15);
  baseline and implementation: [feature-spec index](README.md).
- Evidence: [reporting API](../../backend/Modules/Communications/CommunicationsController.cs),
  [audit writer](../../backend/Shared/Changes.cs).

## Problem and scope

Staff need a trace of important operations, a scoped view of workload
and financial indicators, and an export they can reconcile outside the app.
Report surfaces must not bypass role or building boundaries.

## Acceptance criteria and current evidence

- **M7-01–02:** Mutations and scheduled jobs record action, resource,
  timestamp and actor where applicable. Audit is append-only with SQL
  protection. This is not an exhaustive audit of every required event.
- **M7-03:** Audit is paginated and can be limited to an authorized
  building. Global access requires an administrator. The API does not
  expose the complete entity/actor/action/date filter set.
- **M7-04–07:** Dashboards calculate scoped counts and totals. A scoped
  work-order CSV export bounds the row count, escapes spreadsheet formula
  prefixes, and records the export. A complete per-role dashboard matrix,
  chart alternatives, and optional PDF statements are not verified here.

## API contract

Under `/api/v1`, `GET /dashboard` returns aggregates for the current
caller, `GET /audit` accepts `buildingId`, `page`, and `pageSize`, and
`GET /buildings/{id}/work-orders.csv` requires building read scope.
The export returns CSV or 422 when it exceeds the 10,000-row limit.
See [OpenAPI](../openapi/v1.json).

### M7-05 permission-aware CSV contract (2027-01-01)

Part of [M7-05 #71](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/71).
The work-order export satisfies the requirement for at least one authorized
CSV; an outstanding-balances export is an example, not an additional required
endpoint. Checked Preview is `01f6d71a5b117f862197ff38c86fb0bb167d9d28` and
Main is `ff238f44d617d909114a0ce756c59c028f24e952`. Both have the same existing
export. The dedicated branch starts at that Preview revision; the issue's
project item is In progress and no matching open/merged M7-05 PR was returned
by the scoped lookup. PX-03 #197/#381 is separate work and is not integrated
into this branch.

An enabled administrator or a manager with a stored grant for the target
building may export that building's work orders. A resident or technician grant
alone does not permit export; grants remain additive. Other-building managers
and disabled accounts are denied. Authorization runs
before building existence is checked: an authorized missing building returns
correlated `404 not_found`; an out-of-scope request still returns `403 forbidden`.
An existing building without work orders returns a header-only CSV, not 404.
Previously, an administrator's missing-building request returned 200; the
focused SQL regression reproduced that defect before the existence check.

Success returns `200 text/csv` with attachment filename `work-orders.csv`.
Columns are `Id,Title,Status,Priority,CreatedAt`, UTF-8 encoded with CRLF record
separators. Titles are quoted, embedded quotes doubled and leading whitespace
trimmed; spreadsheet formula prefixes receive a leading apostrophe. Creation
timestamps retain the round-trip format. The query remains building-filtered,
oldest-first and capped at 10,001 candidate rows: 10,000 data rows succeed and
10,001 returns correlated `422 export_too_large`, never a truncated CSV.
No filter, pagination, new filename, header or role permission is introduced.
OpenAPI declares the CSV string success body and ProblemDetails statuses;
the generated client is refreshed. Runtime attachment headers are described
here, not claimed as newly declared OpenAPI header guarantees.

Successful exports retain `work_orders.exported` audit metadata, the building
resource, actor and request correlation. Denied, missing and oversized
requests do not produce a successful export record. No operational entity
is changed; download custody and deletion remain the user's/maintainer's
responsibility after an authorized export.

The agent ran the following locally with synthetic data:

| Check | Actual result |
| --- | --- |
| `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~M705CsvMissingBuilding'` before the fix | Failed as intended: expected NotFound, actual OK. |
| `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~M705Csv\|FullyQualifiedName~RepairTextIsValidatedAndCsvQuotesSpreadsheetSensitiveTitles\|FullyQualifiedName~BuildingPolicies'` after the fix | **8/8 passed** against isolated SQL, covering allowed/denied roles, cross-building isolation, disabled/anonymous accounts, audit attribution, missing/empty buildings, exact 10,000/10,001 limits and existing formula/quote escaping. |
| `.\scripts\Update-OpenApi.ps1` | Passed, build 0 warnings / 0 errors. |
| `dotnet format whitespace backend.Tests\backend.Tests.csproj --include backend.Tests\CsvExportTests.cs backend\Modules\Communications\CommunicationsController.cs --verify-no-changes --no-restore` | Passed after the existing formatter normalized only those files' line endings; workspace-loading warnings remained. |
| `npm run api:generate` / `npm run api:check` / `npm run typecheck` from `frontend` | Passed. |
| `npm test -- src/dashboard.test.tsx -t 'custom layouts preserve scoped CSV export' --maxWorkers=1` from `frontend` | **1/1 passed**, 40 unrelated cases skipped by the selector; existing export button uses the typed scoped path. This is a component test, not a real-browser download. |
| `npm run lint` / `npm run format:check` from `frontend` | Passed. |
| `node --test scripts/api-conventions.test.mjs` | **42/42 passed**. |
| `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md` | Passed; inspected report has **140 operations, 32 retained legacy success-schema gaps, 0 failures** against refreshed Preview `01f6d71`. Metadata completion does not prove full legacy coverage or runtime execution. |
| Generated CSV metadata check / `git diff --check` | Passed: 200 has a CSV string schema, not JSON, and 401/403/404/422 declare ProblemDetails. Only this task's generated tracked build caches were restored after formatting. |

The existing UI and download helper are unchanged. No schema, migration,
index, ERD, normalization, service boundary, runtime/toolchain pin or ADR
decision changes. The building existence lookup uses its existing primary key;
the export's SQL shape and physical indexes remain unchanged. Data model and
dictionary were reviewed; [index rationale](../architecture/index-tuning.md#m7-05-export-admission-2027-01-01)
and [SEC-01](../architecture/threat-model.md#m7-05-export-boundary-2027-01-01)
record the focused impact. ADR 007 remains Proposed and its audit format and
transaction boundary are preserved. No deployment, hosted CI, full browser
acceptance, task-hour allocation, issue closure or Done transition is claimed.

### PR #382 CI remediation (2027-01-01)

The first hosted run failed one of
595 API tests: a January 1 period-boundary fixture expected
`invalid_reading_period` while supplying a future reading date. Its completed
historical month now isolates the intended validation. The isolated M5 browser
also returned 409 when recording yesterday's reading after issuing a period
through today; the [calendar-safe billing fixture](m5-utilities-and-billing.md#calendar-safe-isolated-ci-fixture-2027-01-01-pr-382)
keeps both scenarios valid without changing production rules.

The npm gate reported five High findings in existing development transitives.
Ryan approved exact `ws@8.23.4` and `js-yaml@4.3.3` overrides before adoption;
the [vetting record](../dependency-vetting.md#m7-05-ci-dependency-patches-2027-01-01)
contains artifact, license, age and toolchain evidence. No scanner exception
or image/CI/helper/runtime pin changes. The CSV contract, SQL schema/indexes
and architecture decisions above remain unchanged. Final local/hosted
verification is recorded in [PR #382](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/382);
the earlier local evidence remains a dated record, not an all-green CI claim.

## Data changes

Audit records live separately from operational entities. The
[immutable-history migration](../../backend/Migrations/ImmutableHistory.cs)
protects audit rows from update and delete. Dashboards and CSV exports are
derived views, not new stores. This backfill has no data changes.

## Test cases

**2026-12-08, BE-C07:** The caller-scoped legacy dashboard cache uses
`IMemoryCache` with post-commit invalidation. Role-specific dashboard endpoints
are still live; see the [cache spec and verification](be-c07-read-cache.md).

[ApiTests](../../backend.Tests/ApiTests.cs) cover direct-SQL immutability,
scoped dashboard/cache behavior, and role denial for audit access. Verify
the full audit event list, filter contract, scoped export boundaries and
the deployed dashboards before claiming M7 acceptance.

## M7-01 extension: structured capture

**2026-12-08, M7-01 / BE-C09:** The structured audit extension is specified in
[the versioned pre-implementation spec](m7-01-audit-records.md), with
[ADR 007](../adr/007-structured-audit-records.md) and
[capture architecture](../architecture/audit-capture.md). This extends the
historical baseline above; it does not retroactively claim complete earlier
records or M7-03 filter coverage.

## M7-03 extension: filterable audit viewer

**2026-12-08, M7-03 / #69:** The
[pre-implementation viewer spec](m7-03-audit-viewer.md) extends the historical
baseline with visible entity type/ID, actor, action and inclusive UTC calendar
date filters, metadata search and newest/oldest ordering. The existing page
contract now returns SQL-filtered totals and bounded pages, with stable ID
tie-breaking. Administrator/global and manager/authorized-building scope,
structured M7-01 details and append-only storage are preserved. No schema or
capture changes are needed. Verification and manual procedures belong in
[the M7-03 evidence guide](../testing/m7-03-audit-viewer.md).

## M7-04 extension: personal role dashboards

Part of [M7-04 (#70)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/70).
The dashboard extension adds one named module pool containing only the selected
building's authorized role widgets and shared notification/profile widgets.
Required modules start enabled; users can hide, reorder by drag and drop or
keyboard/touch controls, resize, and reset them. Multiple roles remain additive
without duplicate metering, announcement, or audit widgets.

Personal layouts follow the signed-in account across buildings and browsers.
`GET` and `PUT /api/v1/me/dashboard-layout` derive the account from the session;
they never accept a target user. An additive `DashboardPreferences` table stores
layout metadata with SQL rowversion concurrency. Saved module names do not
authorize data access. Failed loads block edits, failed saves retain an explicitly
unsaved draft, and stale saves require reloading current account state.

The technician queue defaults to the combined Due today and Overdue filters.
Overdue rows are red; due-today rows that are not overdue are yellow. Assignment,
building scope, permitted actions, and local-time deadline semantics are retained.
Development/Local-only synthetic dashboard fixtures preserve existing passwords
and data and are not automatically seeded by migration or deployment.

Regression evidence lives in
`backend.Tests/DashboardLayoutTests.cs`, `backend.Tests/DashboardTestDataTests.cs`,
and `frontend/src/dashboard.test.tsx`. The role matrix, browser procedures, and
account-layout failure checks are in
[the routing smoke guide](../testing/frontend-routing-smoke.md#m7-04-dashboard-acceptance).
Synthetic browser screenshots demonstrate UI behavior, not backend authorization
or a real Entra sign-in. Direct authorization and cross-session persistence are
covered separately by real-cookie, SQL-backed integration tests.
