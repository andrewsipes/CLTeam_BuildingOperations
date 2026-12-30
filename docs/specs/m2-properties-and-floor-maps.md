# Feature spec: M2 properties and floor maps (retrospective)

## PX-01 inventory read amendment (2026-12-29)

The inventory table is independently server-paged, searchable by unit number/
type and filterable by floor/common-space flag, with number/area ordering and
25/50/100 page sizes. Preserve all original columns, status/occupancy meanings,
scope and row ordering defaults. The separate static map still renders complete
geometry and overlays; form choices are not truncated to a table page.
Loading/errors/retry for the map and inventory remain explicit and independent.
No geometry, schema, lease or write workflow changes.
See [PX-01](px-01-server-list-queries.md) for reset/recovery and verification.

- Requirements: [M2 (#10)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/10);
  baseline and implementation: [feature-spec index](README.md).
- Evidence: [property API](../../backend/Modules/Properties/PropertiesController.cs),
  [map and property UI](../../frontend/src/pages.tsx).

## M2-07 unit details implementation plan (2026-12-21)

Requirement: [M2-07 (#22)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/22).
Implementation base: Preview `7ba2cc4ecb08db772916b60d4d0d9fb08cb4bf1a`;
Main checked at `d6d2cd42d320769a2423d2a514f62be58f082e39`.
This section is a pre-implementation contract, not execution evidence.

Extend the existing `/map/[id]?buildingId=...` page with inventory attributes,
authorized current lease and actual occupancy, independently paginated open and
past repairs, meters with corrected recent readings, authorized statements, and
dated lease/occupancy/ownership history. Retain the requested map summary popup
and add a keyboard-accessible link to this full page. Direct URLs and sign-in
return continue to work. A unit visible in shared map geometry does not grant
access to its personal or financial records.

Use read-only building/unit-scoped API projections. Every section independently
checks the current account, building and relationship at the backend; client
permission flags only control presentation. Reuse existing lease membership,
resident-unit, repair and statement scopes, including additive roles. Technicians
see assigned repair records, not leases or finance. Residents never inherit a
previous or subsequent household's terms or statements. Missing units and
wrong-building IDs are not found. Authorized retained history uses the original
archived identity; no mutation control is introduced.

Recent means the newest five readings per meter and the newest five statements
on the first page. Meters, statements, repair lists and dated history have bounded,
stable server pagination. Older meter readings remain available through their
existing scoped reading endpoint. Corrected readings display the effective value,
not an obsolete original. History means recorded lease, occupancy and ownership
periods, rather than a fabricated complete audit of past physical events; repair
status history remains on each linked repair page.

Show loading, empty, restricted, not-found and error/retry states distinctly.
Scope changes discard old data, late responses cannot replace another unit's
view, and a failed optional section does not hide other successfully loaded data.
Common areas have no invented rooms, occupancy or lease. Zero values remain
visible. Unknown/private occupancy is not reported as vacant. Preserve archive
and restore rules, map editing, status colors and shared geometry.

Verification must cover the real SQL authorization boundary, dates/corrections,
unit and building isolation, pagination and archived identity; component view
states and stale responses; and production-browser popup-to-page and direct
navigation for representative roles. No push, polling, writes, dependency,
database migration or new persistent aggregate is part of this task.

### M2-07 implementation and verification (2026-12-21)

Implemented on `m2-07-unit-details`, based on the revisions above. Five typed
GET projections serve the summary, work, meters, statements and recorded
periods; existing lease eligibility and effective-reading queries are shared
rather than reimplemented. Each collection defaults to 25 records at the API
boundary; this page explicitly requests five. A current authorized tenant with
no issued statements sees an empty section, not a misleading access denial.
Calendar dates render unchanged as ISO dates, avoiding previous-day shifts in
negative UTC offsets. Actual timestamps still use localized display.

Before PR preparation, the branch was refreshed to Preview
`4dfde0233a95a701066a940379b028f3367ab3f9`; Main remained
`d6d2cd42d320769a2423d2a514f62be58f082e39`. The intervening shared-hosting
change affects hosted migration target selection, not these read projections.
Its threat-model additions were preserved alongside this feature's additions.
API compatibility and all eight focused SQL integration tests passed again
against that refreshed Preview revision.

Verification completed locally using synthetic SQL fixtures and production
Next.js/API images, not a deployed Preview environment:

| Check | Result and evidence |
|---|---|
| Full backend regression | `scripts/Test-Backend.ps1 -KeepResults`: 477 passed, zero failures, using isolated SQL. Existing lease, billing, map, archival, authorization and sign-in regressions remain green. Final focused rerun below covers the subsequent pagination-default and empty-statement refinement. |
| Focused SQL integration | `scripts/Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~UnitDetails'`: 8 passed. Covers exact unit/building scope, neighbor/technician restrictions, additive roles, current/exclusive-end/cancelled leases, actual occupancy, archived history, all work states, stable paging, 1-100 limits/overflow, correlated ProblemDetails, retired meters/latest corrections, historical billed membership and ownership/common-area boundaries. |
| Frontend regression | `npm test`: 292 passed. After the calendar-date correction, `npm test -- src/unit-detail.test.tsx src/floor-map.test.tsx`: all 15 passed again. Covers zero values, populated/loading/empty/restricted/error/retry states, independent sections, stale responses, 403/404 and popup focus. |
| Production front door | `npm run test:server`: 11 passed. |
| Production browser | `unit-details.spec.ts`: 3 passed against a fresh disposable SQL/demo fixture. Mouse and keyboard popup-to-page, direct URL/sign-in return/reload, resident own versus neighboring data, technician restrictions and direct API 403s. Manager scenario also verifies statement/reading page two, date-only rendering in America/Los_Angeles, and a 390px mobile viewport with no horizontal overflow. |
| Contract and build | API build/publish: zero warnings/errors. `npm run api:check`, `npm run typecheck`, `npm run lint`, `npm run format:check`, `npm run build`, and changed-C# whitespace checks passed. `node --test scripts/api-conventions.test.mjs`: 39 passed; changed-contract checker: zero failures. |

Browser screenshots are local evidence under `artifacts/m207-browser`, including
manager populated, resident restricted and mobile views. The disposable test
stack was removed; existing local applications were not reset. The engineer
subsequently requested a local redeployment: the tested frontend/API images
replaced the old containers, both readiness endpoints returned HTTP 200, and
the existing SQL container, data and sign-in key volume were retained. No schema
migration or dependency was introduced. The API report retains
39 pre-existing success-metadata gaps; they are not new failures or claimed fixes.
The history projection describes recorded periods, not a complete audit trail.

### Integration with lease-expiry reminders (2026-12-21)

Merged Preview `e7180655d584185d92ada07bb460ebb9a178a845`, including
M3-06 tenant expiry reminders; Main remains
`d6d2cd42d320769a2423d2a514f62be58f082e39`. The overlapping lease-list
refactors retain `Access.ReadableLeasesAsync` as the shared eligibility
query. The new reminder-target endpoint uses that same query, preserving
its existing building-staff and overlapping household-membership rules.
Reminder scheduling, lease-specific navigation and unit-detail navigation
remain separate, with both sets of documentation and contracts retained.
The generated frontend client was regenerated from the combined OpenAPI.
On this integration, 34 focused SQL/API-contract tests passed, including
unit-detail privacy, reminder recipient/link access and generator freshness.
The compatibility check against this Preview revision passed with the same
39 pre-existing metadata gaps retained.

## M2-04 fixed cores and reversible unit removal (2026-12-21)

This supersedes the editable-size, unused-only deletion and no-migration
statements in the earlier clarification below. Stairs and elevators have
fixed 90 by 80 layout dimensions, including existing structural features
and recognized legacy common areas. They remain movable and rotatable.
The visible kind is Stairs; the API keeps Stairwell for compatibility.
Corridors and walls retain editable dimensions. Delete button labels stay
constant and are disabled without the corresponding selection.

Removing a saved unit requires a warning and explicit Save layout. The
backend archives the original row rather than deleting it. Active maps,
inventory, pickers, counts and future billing exclude it. Lease, occupancy,
ownership, repair and financial history retain the same foreign keys.
Current/future leases, uncancelled drafts, unclosed repairs, current/future
ownership, unretired meters and unissued lease billing block removal.
New work orders, assignments, reopening and new occupancy/ownership/meter
assignments reject archived units under the shared unit lock.

Restore removed unit explicitly selects the original record, distinguished
by its ID even when numbers are reused. The selected floor receives that
same record only on Save; Cancel makes no persistent change. Restoration
does not reactivate old leases, drafts, meters or repairs. History has an
explicit Include removed units option; archived records have no lease or
period-edit controls. Creating a different unit is not restoration and does
not transfer another record's history.

The forward migration adds nullable Units.DeletedAt, normalizes core sizes
and generic Stairs labels without moving objects, and checks final geometry
before updating. An expansion overlap aborts the entire migration. It does
not reset demo data or expand the approved hosted-migration batch.

## M2-04 floor-wide editing clarification (2026-12-21, historical)

Toolbar follow-up: one visibly grouped, keyboard-accessible Layout toolbar
contains Add unit, Add structural feature, Delete unit, structural removal,
More canvas space, Fit floor, snapping and the Layout object dropdown.
Deleting a saved unit requires confirmation and only stages deletion until
Save layout; Cancel restores it. Only unused units can be deleted. History
rejection or a stale version rolls back the entire save and retains the draft.
Deleting a new, unsaved unit simply removes it from the draft without a
persisted deletion. Changing selection never prompts.
Add structural feature opens an options dialog before creating a draft object.
Choose stairs/stairwell, elevator, corridor or wall; edit its label, rotation
and dimensions; then Add to floor selects the new object for dragging.
Cancel/Escape creates nothing and preserves other floor edits. No doors.
New stairs and elevators default to 90 by 80 layout units, matching the
existing Floor 1 common areas. Dimensions remain editable before and after
adding. Changing kind preserves dimensions the user has customized; reopening
the dialog starts fresh defaults. Existing saved objects are never resized
by these creation defaults. Corridor/wall defaults remain 60 by 40.

Normal and edit-mode unit tooltips show separate rows with bold field labels:
Unit, Area, Status, Maintenance and Type. Occupancy and operational status are
not conflated. Hidden occupancy is Not shared; missing status is Unknown;
common-area occupancy is Not applicable. Structural tooltips show feature
identity/type/geometry, never invented occupancy or billable area.

The user approved one floor-wide draft with explicit Save/Cancel and grid/edge
snapping. This supersedes the per-object save/selection-confirmation behavior
below. Moving between objects retains all edits without a discard popup.
Temporary overlap while arranging is allowed in the draft; Save is blocked
until all changed objects are valid and do not overlap any surviving object.
Touching edges/corners is valid. Existing unrelated overlaps are not rewritten.
Save commits all moves, new units/features and staged feature removals in one
transaction, allowing swaps. Failure retains the complete draft.
Cancel discards the entire floor; floor changes and Finish editing confirm
discard only when dirty. An unfinished new unit can be removed individually.

The standard map contains one stable editing canvas with a visible 10-unit
grid, clear non-scaling object borders and invalid outlines. Pointer gestures
freeze their coordinate transform and never auto-refit during drag/release.
Fit floor/More canvas space deliberately adjust the view. Grid and nearby
object edges snap within six screen pixels, Alt-drag bypasses snapping,
and numeric/keyboard controls retain precision. No doors are introduced.
Administrator/exact-building BuildingManager permissions and shared SQL-backed
map reads remain unchanged. The additive batch API requires rowversions and
exact floor scope, and bounds a request to 1-500 changes. No schema migration.

## M2-04 shared layout editing follow-up (2026-12-20, historical)

Latest review supersedes the separate Properties placement editor: an administrator
or the assigned building manager enables Edit floor layout on `/map` and moves objects in that
same standard map. There is one drawing for the selected floor, not a second
preview or a route change. Normal mode retains tooltips and unit-detail popups;
edit mode selects and moves objects instead of opening a popup. The chosen floor,
legend, status colors and scale are consistent between modes.
All objects are shown while editing; the previous status filter resumes afterward.
Changing floors or finishing editing asks before discarding an unsaved draft.
Save stays in Edit mode and uses the existing versioned API; Cancel restores
saved geometry. Properties retains its inventory and legacy management forms.

In-map unit creation clarification (2026-12-20): Edit floor layout includes
Add unit for both authorized roles. The selected floor is retained; the
manager or administrator enters a unit/common-area label, classification and physical area,
then drags the draft or enters its geometry. Save creates the unit through
the existing inventory endpoint; Cancel discards the unsaved draft. A failed
save retains the entered values. A successful create selects that saved unit,
so subsequent saves update its geometry instead of creating another unit.
Properties also exposes its existing floor/unit forms to administrators;
availability remains restricted to the exact building's manager.

Desktop map rendering uses 85% of the available width and a 20rem height limit
to reduce the oversized-square presentation, with full width at 600px and below.
This is presentation scale, not a change to stored coordinates, physical area,
unit size, occupancy or billing.

The confirmed review scope adds administrator/manager placement of units/common areas and
nonbillable structural features (stairs, elevators, corridors, walls).
The final permission clarification allows a global Administrator or a
BuildingManager assigned to the exact building to change its layout.
Authorized map readers share the saved geometry
on their next map read. Personal dashboard-panel preferences are unrelated.
This includes creating/deleting floors or units and changing unit labels,
classification, floor or geometry through the legacy inventory endpoints.
Administrators retain building/role administration and nonlayout unit attributes.
No separate manager assignment is required for an administrator to edit a layout.
This does not grant administrator-only accounts unrelated manager-only operations,
such as changing unit availability, lease terms or repair-transition overrides.

The properties screen reuses the authenticated API transport and SVG renderer.
Drag, keyboard arrows and exact decimal fields edit a draft; Save commits,
Cancel discards, and stale rowversions return 409 without silently overwriting.
Existing Units retain all nongeometry fields and operational relationships.
`LayoutFeatures` is a separate SQL table, not a second kind of billable Unit.
Floor/building identity is enforced by composite FK and geometry by SQL checks.
The map adds features to its shared geometry cache while preserving independent
role-specific occupancy/repair projection. Structural context remains visible
under status filters; the full floor's coordinate bounds do not rescale.

The additive migration does not rewrite existing data. The explicit local
demo initializer adds examples once without replacing edited Units or features.
The previous hosted-migration approval batch is not expanded automatically.
See [API contract](../architecture/api-conventions.md#m2-04-shared-layout-2026-12-20),
[dictionary](../architecture/data-dictionary.md#layoutfeatures-layoutfeature-m2-04-2026-12-20)
and [validation evidence](../testing/m2-04-interactive-floor-map.md).
The horizontal status legend, pointer tooltip and unit popup remain intact.
The final request is no doors at all, superseding both door-swing drawings and
the proposed editor-only rectangles. Doors are removed from the editor,
viewing maps, API kind contract and initializer. A follow-up migration deletes
only retired Kind 2 rows and prevents recreation. Other saved layout features,
units, leases, manager authorization and shared geometry remain unchanged.
This does not complete the separate histories, same-filter table, polling or
zoom/pan/print backlog.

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

### All-object overlap clarification (2026-12-20)

The engineer explicitly selected all objects, including walls and corridors.
Units/common areas and structural features on the same floor cannot have a
positive-area intersection; touching edges/corners are allowed. Different
floors remain independent. The in-map editor shows an overlap warning and
disables Save without disabling movement or resize controls, so an invalid
draft can be corrected. Programmatic submission is also guarded. The API
enforces the same rule for every geometry writer and returns 409
`layout_overlap`; concurrent writes are SQL-serialized.

This clarification supersedes the fixture-only overlap boundary above.
Existing layouts are not moved, deleted or reseeded. Only the changed object
is compared against the others, permitting one-at-a-time repair; legacy
metadata-only unit edits remain possible without changing old geometry.
Stored four-decimal precision determines edge contact, not floating-point
addition. Operational area, leases, occupancy and billing are unchanged.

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

## M2-04 interactive map extension (2026-12-20)

Requirement: [M2-04 (#19)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/19).
Baseline: refreshed Preview `91a2d6fa87dc194888cdc5ef7576a6903c8d4b37`;
Main checked at `d6d2cd42d320769a2423d2a514f62be58f082e39`.
The engineer requested another Preview pull before implementation; it was already
current. This dated extension supersedes the earlier static-map interaction
description, not the separate M2-05 through M2-09 backlog boundaries.

The standalone map retains the workspace's authorized building picker and adds
native floor and status selectors. "All floors" and "All statuses" preserve the
initial overview. Filtering never changes a floor's full-layout coordinate bounds.
Every interactive SVG unit/common area is a native link with a floor-qualified
accessible name. Its visible operation label, including "Occupied" on green
normal units, makes the colour redundant rather than the only status signal.

Hover or focus opens a hoverable tooltip containing the unit label, permitted
status, area and type. Escape dismisses it without removing keyboard focus.
Tab/Shift+Tab and Enter use native browser navigation. Read-only dashboard and
property inventory consumers retain their existing static SVG/image contracts.

`/map/{unitId}?buildingId={buildingId}` is a dynamic frontend detail route. It
reads only the selected building's existing authorized map response, displays
inventory attributes and permitted status, and provides a return link. Malformed
IDs use Next's not-found route; valid IDs absent from the scoped response show
record-not-found, never another building's record. Local and Microsoft sign-in
return parameters retain the unit target without accepting an arbitrary URL.
API authorization remains authoritative.

Missing status is "Status unavailable"; unknown/private occupancy is "Not shared",
not Vacant. Common-area occupancy/rooms are not applicable. Removed floors fall
back to All floors, empty filters explain why no units are shown, and zero rooms
remain a recorded value. Geometry, links and tooltip data update from the current
map response; this task does not introduce polling.

There is no SQL, map-data API or dependency-manifest change. The existing
Microsoft sign-in endpoint gains an optional validated `unit` return parameter;
its fixed-route redirect, OpenAPI and generated client stay consistent.
The existing `BuildingMap`/`UnitStatus` contract, typed client, memory cache and
write invalidation are reused. Full occupancy/lease/work-order/meter/statement
history remains M2-07; automatic refresh remains M2-08; optional zoom/print
remains M2-09. See the
[requirement and verification evidence](../testing/m2-04-interactive-floor-map.md).

### Visual legend refinement (2026-12-20)

The map legend is a separate `FloorMapLegend` component and visually bounded
panel, with a colour swatch, status label and short explanation for each entry.
It replaces the prose colour-name key in standalone, inventory and embedded
maps. The legend and SVG fills share one presentation palette; status labels
remain visible on the drawing. Occupied is omitted for roles without occupancy
access. Neutral means no highlighted status, not proof of normal operation;
missing status remains explicitly labelled. This is presentation only: API,
SQL, authorization, routing, cache and data-model contracts are unchanged.

### Popup and pointer-tooltip refinement (2026-12-20)

Following review, normal click or Enter opens unit/common-area details in a
native modal dialog over the map, rather than navigating. Floor/status filters,
map position and URL remain unchanged. The popup reuses the scoped detail fields;
Close, Escape or an outside click dismisses it and returns focus to the unit,
or the map if that unit was removed. Background interaction is blocked while
open. Removing the unit or changing buildings removes its popup. Existing
direct unit URLs and modified-click/new-tab navigation remain available for
bookmarks and sign-in return; they are not the default interaction.

The tooltip is a floating, viewport-bounded box beside the mouse, not a layout
module below the drawing. It follows pointer motion, remains hoverable and
dismissible, and anchors beside the focused unit for keyboard input. Scrolling
away dismisses it. These changes do not add an API request or expose more data.
