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
