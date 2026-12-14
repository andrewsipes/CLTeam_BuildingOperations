# Feature spec: M7-03 filterable audit viewer

- Spec author: GitHub Copilot, at the engineer's request.
- Date: 2026-12-08; written before implementation.
- Work item: [M7-03 (#69)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/69).

## Problem and scope

Administrators and building managers need to find the M7-01 records without
downloading the entire audit trail or calling an API manually. Add visible,
combinable entity, actor, action and UTC date filters with server-side search,
ordering and pagination. Preserve all structured audit details and M7-02
authorization/append-only rules. Reading-correction authoring is separate work.

## Existing behavior and integration plan

Checked preview `78fe897fb14838493a2ddbc52851a1696c0a017c` and main
`aab77de6d2835ee912275f60838b47f1be38e484`. Preview includes M7-01 PR #298;
main has the older audit projection. Reuse preview's typed AuditView, scoped
controller query, PageAsync SQL pagination, Collection UI and safe details.
Open PR #299 changes announcement lifecycle handling in the same controller
and generated contracts, not the audit method. Do not copy its unrelated changes.
The project board cannot be read with this token; issue #69 and the engineer's
complete supplied requirements are the available acceptance sources.

## Acceptance criteria

- Visible filters combine using AND; clearing filters resets the results.
- Entity type and optional entity ID select a record's primary audited entity.
- Actor accepts an account ID, display-name fragment or actor kind.
- Action accepts a fragment of the stored semantic action.
- Inclusive UTC calendar dates map to inclusive start/exclusive next-day end.
- Search matches safe metadata, not unrestricted change-set contents.
- Newest/oldest ordering is deterministic with ID as the timestamp tie-breaker.
- Every page and total is computed after authorization and all filters in SQL.
- Changing filters, sort, page size or building resets to page one. Loading,
  empty, validation and request-error states remain explicit.
- Administrators can select all records, including unscoped sign-ins/failures;
  managers can only browse their authorized building. No audit write route.

## API contract

Extend GET `/api/v1/audit` with optional `entityType`, `entityId`, `actor`,
`action`, `from`, `until`, `search` and `sort=newest|oldest`. Existing buildingId,
page/pageSize and Page<AuditView> response remain compatible. `from` is inclusive;
`until` is exclusive; timestamps accept explicit offsets and compare as instants.
Invalid binding/text lengths/sort/pagination produce correlated 400 responses;
empty or reversed timestamp ranges produce correlated 422 invalid_date_range.
Keep existing administrator/global and manager/explicit-building authorization.
No filter may broaden that scope, including totals and name matching.

## Data changes and architecture

No schema, mutation, capture or migration changes. Filtering and projection stay
in the existing ASP.NET/EF read boundary; Next.js submits query parameters only.
Extend the audit architecture note; ADR 007 remains Proposed and unchanged.

## Test cases

SQL-backed API tests cover each filter, combined filters, UTC boundaries/offsets,
name/ID/system actors, literal search, deterministic multi-page results/totals,
invalid input, empty results and cross-building/role denial. Existing M7-01 and
immutability regressions remain required. Component tests exercise visible
controls, applied versus draft filters, clearing, pagination reset, date
conversion, errors and scope switches. Validate generated OpenAPI/client,
frontend checks, real SQL suite and local deployed UI/API smoke separately.

## Open questions

None blocking. This does not claim release acceptance of the full Scenario A/B
domain workflows; the viewer must preserve and locate their recorded events.

## Dropdown follow-up (2026-12-08)

At the engineer's request, entity type, actor and action gain native dropdowns
with All and Custom value choices. Custom inputs retain the original entity,
actor-fragment/ID and action-fragment semantics. Dates remain calendar inputs;
entity ID and metadata search remain text fields. Apply/Clear and server paging
behavior remain unchanged.

`GET /api/v1/audit/filter-options?buildingId=...` returns distinct entity types,
actions and actor identities/names from the entire authorized audit scope, not
just the visible page. Both read endpoints share authorization and actor-name
projection. Managers cannot obtain other buildings' or global metadata.
Options refresh on scope/data refresh; late responses cannot leak old-scope
choices. Loading/failure is explicit, and custom values remain usable if option
loading fails. No schema, mutation, capture or authentication change.

Follow-up baseline: preview `241b0f1792c577fb2311a7e047124a7acbfc932a`,
main `aab77de6d2835ee912275f60838b47f1be38e484`. Preview now contains
the viewer implementation from PR #302. Open PRs #299/#300/#301 do not change
the audit filter controls or options endpoint. Changes remain local; no push
or PR update is authorized.

The engineer subsequently requested preview integration and local redeployment.
The branch was fast-forwarded to preview `543c628` on 2026-12-08, preserving
the dropdown scope above. Generated contracts were refreshed against the
combined implementation; deployment and regression evidence are in
`docs/testing/m7-03-audit-viewer.md`. No publishing was requested.

The engineer subsequently authorized creating a PR into `preview` on
2026-12-08. Issue #69 remains open; this authorization does not approve
issue closure or release acceptance.
