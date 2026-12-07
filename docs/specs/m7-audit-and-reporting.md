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

[ApiTests](../../backend.Tests/ApiTests.cs) cover direct-SQL immutability,
scoped dashboard/cache behavior, and role denial for audit access. Verify
the full audit event list, filter contract, scoped export boundaries and
the deployed dashboards before claiming M7 acceptance.
