# Feature spec: M2 properties and floor maps (retrospective)

- Requirements: [M2 (#10)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/10);
  baseline and implementation: [feature-spec index](README.md).
- Evidence: [property API](../../backend/Modules/Properties/PropertiesController.cs),
  [map and property UI](../../frontend/src/pages.tsx).

## M2-03 persisted floor layouts (2026-12-16)

Part of [M2-03 (#18)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/18).
Based on Preview `399da098e18461547de1dc9d7ea4ab209e7ac1d0`;
Main checked at `d6d2cd42d320769a2423d2a514f62be58f082e39`.
This is a bounded fixture and acceptance-evidence change, not completion of
M2-04 through M2-09 or a new map architecture.

Each floor's layout is already relational data: `Floors.BuildingId` identifies
the building; each `Units` row identifies its floor/building and stores decimal
`X`, `Y`, `Width`, `Height`. `IsCommonSpace` uses that same geometry for stairwells,
elevators, basements and roofs. Diagram dimensions are not physical area;
editing geometry does not recalculate square metres, billing or occupancy.
The existing authorized map endpoint returns those values and the SVG renders
them, rather than choosing a frontend template by building name.

Fresh demo fixture **v3** makes the difference observable:

- Aurora retains its five-unit horizontal row and existing common-area layout.
- Cedar uses three units on the first row and two on the second, with different
  widths/heights. Its first-floor stairwell occupies a side column and its
  elevator fills the second row's remaining position. Basement and roof shapes
  also differ from Aurora.
- All 16 floors have persisted geometry. Seeded rectangles on each floor have
  nonnegative coordinates, positive dimensions and do not overlap. This is a
  fixture-quality guarantee, not a new general overlap-validation rule.
- IDs, counts, random-number sequence, Aurora 4B, leases, financial data, repair
  scenarios and role scopes remain unchanged.

Repeat v3 seeding preserves edited geometry and existing progress. Earlier
fixtures are explicitly refused, not silently rewritten; use a fresh, separately
named disposable database for the new synthetic layouts. Existing databases
still run normally without reseeding. The existing editor supports coordinate
changes for units/common areas; no new editor, polygon format or JSON import
endpoint is required by this rectangle-based implementation.

### Acceptance and architecture evidence

[MigrationSeedTests](../../backend.Tests/MigrationSeedTests.cs) verifies distinct
layouts on every paired floor, valid/nonoverlapping seed geometry, reproducibility
including all coordinate fields, preserved edits on repeat seeding, and refusal
of v1/v2 fixtures without replacement.
[FloorLayoutTests](../../backend.Tests/FloorLayoutTests.cs) exercises fractional
unit/common-area coordinates through HTTP, a warm geometry cache and a separate
SQL context; floor moves/geometry edits must not change live unit status.
The [browser scenario](../../frontend/e2e/floor-layout.spec.ts) compares every SVG
rectangle and floor extent with the actual API response for both buildings,
then edits a unit and a common area using the existing form and verifies them
after reload. [Executed results and manual checks](../testing/m2-03-floor-layout-data.md)
record the verification boundary.

ARC-08 routes, DTOs, responses, errors and generated contracts are unchanged.
The existing relational model/dictionary, SQL constraints, Proposed ADR 002,
geometry-cache ADR 005 and frontend ADR 006 remain accurate: no migration,
table, column, index, endpoint, dependency, service boundary or deployment
mechanism is added. SEC-01 identity, authorization, privacy, cache/status
separation and threat ownership are unchanged; only synthetic fixture coordinates
and their verification change. This does not claim an updated security audit.

## M2-02 derived status extension (2026-12-15)

Part of [M2-02 (#17)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/17).
Implemented from Preview `10717ae57089e59280012ea31f0b972081685723`;
Main checked at `d6d2cd42d320769a2423d2a514f62be58f082e39`.
This dated section supersedes earlier lease-derived occupancy, Resolved-as-open,
and no-schema-change statements. It does not complete M2-03 through M2-09.

| Dimension | Rule |
|---|---|
| Occupied / Vacant | Derived from an actual Occupancy whose interval and noncancelled parent lease both include the current UTC date, using inclusive From/exclusive Until. A lease without occupancy, a draft, future move-in, ended occupancy, cancelled lease or expired lease does not establish occupancy. |
| Open issue | At least one caller-visible Submitted, Triaged, Assigned or OnHold work order. |
| Under maintenance | At least one caller-visible InProgress work order. Resolved, Closed and Cancelled are inactive; reopening to InProgress restores maintenance. |
| Unavailable | Scoped BuildingManager explicitly sets a trimmed, nonblank reason of at most 500 characters. Clearing removes the marker/reason. Administrator alone does not grant this write permission. |
| Display priority | Unavailable > Under maintenance > Open issue > Normal. Occupancy remains independent and visible alongside operation for staff. |
| Privacy | Common areas have no occupancy. Nonstaff occupancy is null, not Vacant. Repair states use existing caller-visible work scope. The technician dashboard additionally strips occupancy and narrows repairs to current assignments even for additive roles. Reasons are staff-only and excluded from map/unit-list JSON, shared geometry and audit text. |

`GET /api/v1/buildings/{id}/map` adds `unitStatuses` while retaining the legacy
ID arrays. `GET /api/v1/buildings/{id}/units/{unitId}/availability` returns
the current marker, reason and base64 rowversion to authorized property readers.
The same URI accepts manager-only PUT with `isUnavailable`, `reason`, `version`.
Missing/badly shaped input returns 400, invalid reason/state combinations 422,
and stale revisions 409, including unchanged replayed writes. There is no manual
setter for occupancy or a derived repair state.

The UI shows readable operational labels and severity colors in the map and
staff inventory. The selected-unit editor loads availability separately, retains
failed edits and offers an explicit discard-and-reload action. Missing data is
reported as unavailable, never assumed Normal/Vacant. Status is recomputed on
each map request; polling/focus refresh remains M2-08.

Only nullable `Units.UnavailableReason` is persisted: null means no marker.
This avoids contradictory boolean/reason columns and duplicated derived states.
The additive migration preserves existing unit IDs, geometry, versions and
history; no occupancy or reason is inferred or seeded. An availability update
does not stop access, leases, occupancy, billing or work orders.
See [model](../architecture/data-model.md), [dictionary](../architecture/data-dictionary.md),
[API conventions](../architecture/api-conventions.md) and
[focused SQL tests](../../backend.Tests/UnitStatusTests.cs).

## Problem and scope

Staff need to maintain a building's inventory and floor layouts. Residents
and technicians need location context without getting access to property
administration or other households' occupancy data.

## Acceptance criteria and current evidence

- **M2-01–03:** Scoped staff can manage buildings, floors, and residential
  units or common spaces. Units store rectangle coordinates and dimensions.
  Authorized map data includes occupancy derived from current leases and
  repair markers derived from caller-visible work orders. Version and
  referenced-record checks protect property edits and deletes.
- **M2-04–07:** The current UI renders an SVG with unit labels, a color
  legend, and a staff inventory table. The SVG is an image, not a
  keyboard-operable unit picker. A per-unit keyboard/detail flow, the
  full unit-detail acceptance criteria, and deployed accessibility
  verification are not established. The API omits occupancy for callers
  outside the staff view and scopes technician maps to assignments.
- **M2-08–09:** The workspace refreshes after relevant changes; no
  interval/focus refresh or optional zoom/print behavior is credited here.
  The M4 spec records the difference between current map markers and
  M4's active-state definition.

## API contract

Under `/api/v1`, `/buildings` and `/buildings/{id}/floors` or `/units`
manage inventory. `GET /buildings/{id}/map` returns floor and unit geometry,
optional occupied-unit IDs, and visible work-order unit IDs.
`GET /buildings/{id}/maintenance-units` supplies scoped repair choices
without granting property-management access. See [OpenAPI](../openapi/v1.json).

## Data changes

Buildings, floors, and units retain their relationships, layout geometry,
and common-space flags in SQL Server. Occupancy and repair indicators
are derived, not separate editable map states. No schema change in this PR.

## Test cases

**2026-12-08, BE-C07:** The map geometry cache uses `IMemoryCache` with
post-commit invalidation; live status and building authorization are unchanged.
See the [cache spec and verification](be-c07-read-cache.md).

[PermissionTests](../../backend.Tests/PermissionTests.cs) cover layout
editing scope, resident map access with property management denied, and
assigned-technician visibility. [LifecycleTests](../../backend.Tests/LifecycleTests.cs)
cover referenced deletes and stale versions; [ApiTests](../../backend.Tests/ApiTests.cs)
cover map cache invalidation. Still needed: real-browser keyboard and
accessible-name checks for each unit and end-to-end unit-detail/map behavior.

## M2-01 inventory extension (2026-12-13)

Requirement: [M2-01 (#16)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/16).
Implementation starts from preview `e5327bb930099c1c58d08156a8bd7b46b83968ac`;
main was checked at `aab77de6d2835ee912275f60838b47f1be38e484`.
This extension supersedes the earlier M2-01 field coverage and no-schema-change
statement, not the separate M2-02 through M2-09 acceptance boundaries.

| Inventory | Persisted fields and management |
|---|---|
| Building | Name, address, contact (200 characters), status (Active or Inactive); administrator creates/deletes unused buildings; administrator or scoped manager edits. |
| Floor | Existing `Number` is level (including negative basement levels); `Name` is label. Scoped create/edit/delete retain unique building/level and referenced-record guards. |
| Unit | Number, type (Apartment, Commercial, Storage, Parking), positive area in square metres, room count (integer 0-1000), floor, and existing layout geometry. The staff inventory displays these attributes and forms edit them. |
| Common area | Existing `Unit.IsCommonSpace` representation, editable label/area/floor/geometry; stairwell, basement, elevator, roof and arbitrary similar labels. Type and rooms are null, not apartment defaults. No additional common-area table or relationship. |

**Building-status clarification (2026-12-13):** the engineer confirmed exactly
`Active` and `Inactive`, replacing the initial free-text assumption. Create/edit
forms use a dropdown; API/domain validation and SQL enforce the same two states.
New buildings default to Active; omitted updates preserve the saved state.
Status is not an access switch or M2-02's derived unit occupancy/repair state.
Common areas remain available for repairs and excluded
from billing. Ownership, lease, meter, repair or statement history blocks
switching between unit and common-area classification.

### Compatibility and persistence

The generated `PropertyInventory` migration adds four columns and three SQL
CHECKs. It preserves existing inventory and relationships: building contact
backfills to empty, status to `Not recorded`, unit type/rooms to null.
Unknown historical attributes are not fabricated. Older create requests may
omit the additions (building: empty contact/Active; non-common unit:
Apartment/0); older updates preserve existing new attributes. New UI forms
require explicit contact/status and non-common unit type/room count. A common-area
write clears inapplicable type/rooms. Null type/rooms on legacy inventory display
as `Not recorded`; zero rooms remains a valid recorded value.

The subsequent `BuildingStatusOptions` migration retains the existing string
column, adds the closed-domain check and Active SQL default, and changes only
the original Cedar demo value when the reserved identity and v2 seed marker
match. Other unrecognized historical statuses, including `Not recorded`, stop
the upgrade for explicit classification; they are not silently made Active.
No database reset or history rewrite is required. Fresh demo seed v2 has Aurora
Active and Cedar Inactive; repeat seeding still preserves existing progress.

Request validation rejects invalid enum names, out-of-range/fractional room
counts, unsupported supplied status, excessive text and invalid geometry.
Existing backend authorization, composite building/floor keys, pagination,
audit redaction and post-commit map-cache invalidation remain authoritative.
Building contact/status are redacted in audit snapshots; unit type/rooms are
safe structured fields. OpenAPI and generated client types include the additions.
No new service, frontend rendering boundary, dependency or deployment target.
See [Proposed ADR 002](../adr/002-database-engine-and-hosting.md),
[data model](../architecture/data-model.md), and
[dictionary](../architecture/data-dictionary.md).

### Synthetic seed and validation

Demo seed version 2 retains stable IDs, Aurora 4B, 60 leased units, financial
history and signature scenarios. Each building has contact/status, all four
unit types and room counts, six existing levels plus basement/roof levels, and
four common areas: Stairwell, Basement, Elevator, Roof. There are 68 inventory
rows: 60 non-common units and eight common areas. Repeat seeding is a no-op;
older version-1 fixtures are explicitly refused rather than rewritten. Use
a fresh, separately named disposable database for this expanded fixture.
The small isolated API-test seed also records the new attributes.

[PropertyManagementTests](../../backend.Tests/PropertyManagementTests.cs)
cover field round trips, every type, zero rooms, common-area CRUD, cross-building
rejection, authorization, validation, compatibility, ownership conversion guards,
audit redaction and map refresh. [MigrationSeedTests](../../backend.Tests/MigrationSeedTests.cs)
cover retained-data upgrade, current fixture reproducibility/idempotence and
old-fixture refusal. [Frontend cases](../../frontend/src/properties.test.tsx)
cover display, form payloads, common-area fields and denied roles.
The [validation checklist](../testing/m2-01-property-inventory.md) gives exact
commands and manual cases. Local results are evidence for this worktree only;
they do not imply a commit, PR, Preview merge or deployment.
