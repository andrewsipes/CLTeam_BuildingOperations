# M2-03: persisted floor-layout data

Part of [task #18](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/18).
Local branch: `m2-03-floor-layout-data`, based on Preview
`399da098e18461547de1dc9d7ea4ab209e7ac1d0`.
Main checked at `d6d2cd42d320769a2423d2a514f62be58f082e39`.
See the [feature spec](../specs/m2-properties-and-floor-maps.md#m2-03-persisted-floor-layouts-2026-12-16)
and [seed runbook](../architecture/migrations-and-seed.md).

## What changed and why

The application already stores rectangles in SQL and has an authorized layout
editor. Reusing these avoids a second source of truth or a polygon/import
feature that the requirement does not demand.

Fresh fixture v3 changes only coordinate generation: Aurora's existing layout
is retained; Cedar has two rows with different dimensions and common areas.
All eight floors per building have geometry, including basement and roof.
Synthetic IDs, unit numbers, financial data and repair examples stay stable.
The random-number call sequence is unchanged.

This is not a schema migration. Existing databases are not relaid out. Repeat
v3 seeding preserves edits; v1/v2 fixtures are explicitly refused rather than
reset. Use a new disposable fixture to see the new Cedar layout.

## Automated coverage

| Requirement or edge | Evidence |
|---|---|
| Layout is stored, not just drawn | `FloorLayoutTests` posts/updates fractional rectangles through HTTP, reads map values and queries a separate SQL context. |
| Units and common areas | Both `IsCommonSpace` values exercise the same persistence path; the browser edits Cedar 1A and Elevator. |
| Two genuinely different buildings | `MigrationSeedTests` compares coordinate sets on every paired floor, not merely names/IDs; the browser compares actual layouts. |
| Complete, usable seed geometry | All 16 floors are populated; each shape has positive dimensions/nonnegative coordinates and no seeded same-floor overlap. This does not impose a new editor overlap rule. |
| Cache/floor association | Tests warm the map before creation/update and verify changed coordinates and a move to another same-building floor. |
| Status is independent | Geometry/floor updates preserve the unit's live status. Existing role/privacy/status regressions remain applicable. |
| Reload persistence | Browser edits use the actual form and are re-read after a full page reload. Every SVG rectangle and viewBox is checked against API geometry. |
| Repeatability and retained progress | Coordinate fields are part of the fresh-database fingerprint. Repeat v3 seeding preserves geometry edits, repair progress, credentials and contact/account edits. |
| Older fixture safety | Both v1 and v2 markers fail without replacing existing inventory or creating credentials. Historical v2 migration tests are retained unchanged. |

Run SQL-backed cases from the repository root using the existing isolated
SQL harness, not a connection to the ordinary application database:

```powershell
.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~MigrationSeedTests|FullyQualifiedName~FloorLayout|FullyQualifiedName~PropertyInventory|FullyQualifiedName~Map'
```

From `frontend`, run the existing checks with the pinned Node/npm toolchain:

```powershell
npm run lint
npm run format:check
npm run typecheck
npm test
npm run test:server
npm run build
```

Run the browser suite through the existing disposable signature harness after
initializing a fresh v3 fixture; see the seed runbook and
`scripts\Test-SignatureScenarios.ps1`. The harness discovers the new
`e2e\floor-layout.spec.ts` automatically and isolates backend rate-limit counters
between scenarios. Do not point mutation scenarios at the normal application.
`SIGNATURE_BASE_URL` must be a disposable `http://localhost:<port>` origin and
`DEMO_PASSWORD` must come from private configuration, never a committed value.

## Executed local results (2026-12-16)

| Check | Result |
|---|---|
| SQL harness with the combined filter above | PASS: 36/36 tests, including migration/seed, map, property validation, authorization and privacy regressions. |
| SQL filter `FullyQualifiedName~FloorLayoutRectanglesPersistAndEditsRefreshGeometryWithoutChangingStatus` | PASS: 2/2 after strengthening warm-cache checks. |
| SQL filter `FullyQualifiedName~EarlierDemoFixtureIsRejectedWithoutReplacingExistingInventory` | PASS: 2/2 after adding retained common-area geometry, identity and rowversion assertions for v1/v2. |
| `npm run lint`, `npm run format:check`, `npm run typecheck` | PASS, repeated after the final browser-test edit. |
| `npm test` | PASS: 214/214 component tests. |
| `npm run test:server` | PASS: 8/8 server tests. |
| `npm run build` | PASS: production build and route generation. |
| Existing `Test-SignatureScenarios.ps1` harness, including the new layout scenario | PASS: all 6 isolated real-browser scenarios. |

The browser run covered SQL-backed SVG geometry on all 16 floors, apartment
and shared-area edit/reload/restore, manager repair controls, the Aurora 4B
repair lifecycle, month-end billing/payment, overlapping lease activation,
and availability/concurrency/privacy regressions. The final focused SQL runs
repeat cases from the 36-test run; they are not additional unique tests.

Local frontend checks used the cached pinned Node 24.22.3/npm 11.19.1 Linux
toolchain. The browser suite used installed Microsoft Edge through a
session-only adapter, a production frontend bundle, and a separately named
disposable SQL/API/frontend stack. An initial run stopped at sign-in because
the adapter omitted the randomly allocated origin from the backend's allowed
origins. Correcting that adapter's exact origin produced the six passing
scenarios; application origin/CSRF protection was not weakened. The disposable
stack and its volumes were removed afterward. No hosted CI or preview
deployment is claimed, and the ordinary application was not restarted/reseeded.

### Actual browser captures

These are synthetic Floor 1 SVG captures from the passing M2-03 scenario,
before temporary edit/restore checks, not mockups:

![Aurora Floor 1: five units in one row and shared areas below](evidence/m2-03/aurora-floor-1.png)

![Cedar Floor 1: two rows, side-column stairwell and second-row elevator](evidence/m2-03/cedar-floor-1.png)

## Manual validation

1. In a separate fresh v3 demo environment, sign in as the building manager
   `mihai` using its configured private demo password.
2. Open **Properties**, select Aurora Residence and inspect Floor 1. Its five
   units form one horizontal row, with the common areas underneath. Select
   Cedar Residence: units use two rows, the stairwell is a side column, and
   the elevator occupies the remaining second-row position. Basement/roof
   shapes also differ. Cedar's Inactive building status does not remove access.
3. Under **Edit floors and unit layouts**, select Cedar `1A`. Change
   **Updated map x/y/width/height** to valid values (coordinates at least zero,
   dimensions at least `0.0001`, all at most `1000000`, up to four decimal
   places). Save, reload the page and select it again. Values and rectangle
   must reflect the saved data. Repeat for `Elevator` to verify a common area.
4. Confirm number/type/area/rooms, occupancy and operational status did not
   change just because its rectangle moved. Area in square metres is separate
   from diagram width/height.
5. Restore the original coordinates if retaining the disposable fixture.
   Repeating the same v3 seed must preserve edits rather than reset them.
   Do not attempt to convert a retained v1/v2 fixture by changing its marker.

## Architecture and scope boundary

Existing API authorization, request validation, geometry-cache invalidation,
live status/privacy and SQL floor/building relationships remain authoritative.
ARC-08 contracts, OpenAPI/client types, data model/dictionary, ADRs 002/005/006,
and SEC-01 threat ownership require no structural changes. No new dependency,
endpoint, schema, auth flow or deployment boundary is added.

M2-04 through M2-09, including keyboard unit picking, filters, focus/interval
refresh and optional zoom/print, are separate tasks. These checks do not claim
their completion or hosted accessibility/load/security acceptance.
