# Feature spec: M2 properties and floor maps (retrospective)

- Requirements: [M2 (#10)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/10);
  baseline and implementation: [feature-spec index](README.md).
- Evidence: [property API](../../backend/Modules/Properties/PropertiesController.cs),
  [map and property UI](../../frontend/src/pages.tsx).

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
