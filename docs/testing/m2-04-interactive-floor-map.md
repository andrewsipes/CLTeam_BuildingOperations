# M2-04 interactive floor map

Work item: [#19](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/19).
Local branch: `m2-04-interactive-floor-map`, based on Preview `91a2d6f`.
Main comparison: `d6d2cd4`. This evidence does not imply a commit, PR, integration,
deployment or approved issue closure.

The dated shared-layout follow-up below supersedes the earlier frontend-only
API/model boundary and historical test totals. The final door-removal follow-up
supersedes all historical door graphics, selection and creation behavior.
Local deployment is verified separately; no hosted release or integration is claimed.
The final administrator-permission clarification supersedes historical
manager-only layout assertions; its verification is recorded in the final section.

## Requirement review

| Requirement | Preview baseline | Remediation / evidence |
|---|---|---|
| Render layout and live status, not an image | Present | Reuse stored rectangles and typed map response; SQL edit/reload browser scenario checks actual coordinate and status changes. |
| Choose building and floor | Building picker present; floor picker missing | Reuse workspace building scope; add native Floor selector, including All floors. |
| Colour plus a non-colour status cue | Operation labels present | Preserve operation labels; explicitly show Occupied for green normal units. |
| Legend | Present | Preserve priority, colours and role-visible repair explanation. |
| Filter/highlight status | Missing | Native status filter, including unknown status and permitted occupancy; no coordinate rescaling. |
| Tooltip on hover and focus | Native SVG title only | Visible, described, hoverable tooltip with Escape dismissal. |
| Click/Enter opens unit details | Missing | Native SVG links to `/map/[id]`; scoped read-only detail and sign-in return. |
| All map functions keyboard usable | Missing | Native selectors and links; browser uses Tab, arrow keys, Enter and Escape. |
| Automated map accessibility, no critical violations | No map-page audit | Browser runs existing axe-core 4.14.1 across WCAG 2/2.1/2.2 A/AA tags and attaches results. The assertion requires zero violations, not merely zero critical ones. |

## Validation

Use the project's pinned Node 24 and existing dependencies. From `frontend`:

```text
npm test
npm run lint
npm run format:check
npm run typecheck
npm run test:server
npm run build
npm run api:check
```

Final frontend results: 232/232 tests, 11/11 server tests, lint,
formatting, TypeScript, generated-client consistency and production build PASS.
The build lists `/map/[id]` as dynamic. Existing audit-test `act(...)` and
dashboard-list-key console warnings remain unrelated to the map change.

Backend commands/results:

```text
.\scripts\Test-Backend.ps1 -KeepResults -Filter "FullyQualifiedName~MicrosoftSignInTests|FullyQualifiedName~ApiContractTests"
```

PASS: 40/40, including valid map-unit return, invalid ID, external-looking
return value, unrelated workspace destination and current OpenAPI consistency.
Provider callbacks/backchannel are mocked; no live Microsoft sign-in occurred.
OpenAPI regeneration uses the same build properties as `Update-OpenApi.ps1`;
`npm run api:generate` updates only the optional auth query field.
`dotnet format whitespace` verification passes for the two touched C# files.

Against a freshly seeded, separately named disposable localhost SQL/backend/
production-frontend stack, with synthetic credentials provided privately:

```text
npm run test:e2e -- --grep "M2-04|M2-03"
npm run test:e2e -- --grep "M2-02"
```

The local Windows runner uses the installed Edge executable and a session-local
Playwright config rather than downloading a browser. Linux builds use the
existing pinned Node dependency volume; the Windows runner uses the existing
matching Playwright package. Neither the retained application nor its SQL/key
volumes are reset or seeded.

The session runner executes the equivalent Playwright CLI with its session-local
config and `--reporter list,json`. JSON reports retain the audit and screenshot attachments under
ignored `artifacts/m204-browser-report-*.json`.

The M2-03/M2-04 combined run passed 4/4, and the isolated M2-02 regression
passed 1/1, with no skipped cases or flaky retries. The final M2-04 run passed
3/3 after the mixed hover/focus correction and audits all statuses, not just the
filtered normal/common-area view. The five focused component cases, lint, formatting,
types and production build were rerun and passed after that correction.

Final axe result: zero violations, 22 passing rules, one incomplete
`color-contrast` rule for 14 SVG text nodes. Axe could not determine their
backgrounds because the text overlaps the drawing rectangles. This was not
silently treated as a passing contrast check: screenshot inspection confirms
the labels are readable, and relative-luminance calculations for the actual
`#172c3c` text give 7.34:1 on unavailable red, 8.49:1 on maintenance blue,
8.54:1 on issue orange, 9.07:1 on occupied green, 11.44:1 on neutral gray,
13.72:1 on the map canvas and 14.36:1 on white. Every combination exceeds
4.5:1. The incomplete finding remains in the raw audit, with this manual
verification recorded separately; the axe rule was not disabled.

Extracted synthetic evidence: `artifacts/m204-evidence/map-axe-audit.json`,
`interactive-floor-map.png`, and `unit-detail.png`. The retained normal and
M2-03 review sites each returned readiness 200 after testing. All disposable
M2-04 containers/volumes and the temporary native-runner junction were removed.

Initial failures were resolved rather than counted as passes: the session
harness needed production mount preparation and the existing native dependency
path; keyboard tests needed real Tab traversal and completed sign-out; the denied
building assertion needed the API's existing masked 404, not 403; Microsoft
sign-in needed a real unit-return fix and regenerated OpenAPI. Combining the
old M2-03 rename scenario with M2-02's fixed original-name fixture caused
interference, so M2-02 runs against a separate fresh disposable database.

## Edge cases and boundaries

Component cases cover changed status responses, removed floors, empty filters,
full-layout bounds, unknown status, private occupancy, common areas, zero rooms,
tooltip hover/focus/Escape and existing static consumers. Browser cases cover
real persisted geometry/status edits, keyboard selection and navigation, pointer
navigation, direct detail sign-in return, scoped/malformed not-found, resident/
technician privacy and a 360px viewport.

The latest hover/focus event owns the tooltip, so keyboard focus can override a
mouse resting on another unit, and subsequent hover can override older focus.
The browser regression uses Tab then Shift+Tab with the pointer on the other
link; Escape preserves the native link and visible focus.

The full M2-07 history page, M2-08 polling, and M2-09 zoom/pan/print are not
implemented or claimed by this change. API conventions, ERD/dictionary, map-data
contracts and cache semantics are unchanged. The Microsoft sign-in endpoint's
optional unit parameter is regenerated into OpenAPI/client; mocked-provider
tests verify valid return, malformed IDs, external-looking values and an
unrelated destination.
The ADR/rendering strategy and I3/E2 threat-model notes document the new frontend
navigation without implying a new authorization boundary.

## Engineer review refinements (2026-12-20)

The engineer requested a dedicated visual legend, modal rather than page
navigation for normal unit activation, and a tooltip beside the pointer rather
than a separate block under the map. These requests supersede the default
navigation and tooltip placement described in the original evidence above:

- `FloorMapLegend` displays shared-palette swatches and status labels in a
  separate panel. Occupancy entries remain permission-dependent; neutral does
  not imply health.
- Click/Enter opens the existing scoped detail fields inside a native dialog.
  Close, Escape and backdrop dismissal preserve filters/URL and return focus.
  Removed units and building changes clear the popup. Existing direct detail
  bookmarks and modified-click navigation remain supported.
- The tooltip is portalled to the document body and positioned next to the
  pointer, with viewport clamping and no layout shift. Keyboard focus anchors
  it beside the unit. It stays hoverable and Escape-dismissable. Pointer
  tooltips dismiss on scroll; focused tooltips reposition during keyboard
  scrolling instead of disappearing.

No dependency, API, SQL, authorization, cache or data-model change is introduced
by these refinements. Root/frontend instructions and the installed Next client
component guide were checked; Preview remains `91a2d6f`, Main `d6d2cd4`.
The original open authentication-related PR overlap remains unchanged.

Focused regressions cover popup focus/filters/URL, removal without later
reopening, backdrop/cancel, common-area/private fields, modifier-click, matching
legend/map fills, pointer following, edge positioning and keyboard scrolling.
The full frontend suite passed 235/235 after the main refinement. The subsequent
keyboard-scroll correction passed all eight focused cases, lint, formatting,
TypeScript and production build. Real-browser tests additionally audit the
popup, assert native focus containment/return and verify narrow-screen privacy.

Final refinement verification: all three isolated production-browser scenarios
PASS. The final removed-unit/no-reopen guard also passed the eight focused
component cases, lint, formatting, TypeScript and production build. The retained
application was then redeployed with that exact final frontend BUILD_ID;
readiness returned 200 and the original backend and SQL container IDs remained
unchanged. No migration, reseed, password change or dependency install occurred.

The deployed Edge smoke passed local sign-in, visual swatches, floor/status
controls, stable coordinates, pointer tooltip placement, Tab/Escape, Enter
popup, focus containment/return, Close/backdrop dismissal, preserved filters/URL,
second-building scope and 360px map/popup layout. The deployed map audit reports
zero violations and 24 passing rules; the popup audit also reports zero
violations. The map retains the incomplete SVG `color-contrast` finding for
14 nodes, covered by the manual contrast calculations above rather than
suppressed or claimed as an automated pass.

Desktop map/tooltip, desktop popup and mobile popup screenshots were inspected:
`artifacts/m204-evidence/deployed-floor-map.png`,
`deployed-unit-popup.png` and `deployed-mobile-popup.png`. The matching audit
files are `deployed-axe-audit.json` and `deployed-popup-axe-audit.json`.
The local review URL is `http://localhost:8090/map`. These are uncommitted local
changes on the existing isolated branch; no push, PR or issue closure occurred.

### Horizontal legend follow-up (2026-12-20)

The legend's semantic `aside` inherited the navigation sidebar's fixed
15rem width. The legend now explicitly fills its available width and its
responsive grid uses 10rem minimum tracks: five entries share a desktop row
and wrap on narrower views rather than causing horizontal overflow. No API,
schema, authorization, privacy, cache, ADR or data-model boundary changes.
The new browser geometry assertion reproduced the original width failure
before the CSS change.

The related-task review confirmed that M2-03 stores unit/common-area coordinates
and the current editor changes them. The synthetic fixture has stairwell and
elevator records only on Floor 1; doors and corridors have no representation.
The engineer selected persisted, editable structural features rather than
decorations. The engineer subsequently confirmed that all floor-plan objects
must be positionable, stored in the database, editable only by the assigned
building manager and shared with authorized map viewers. The implementation
below follows that confirmed scope, not customizable page-panel placement.
Related M2-05's same-filter list/table,
M2-07's authorized histories, M2-08's refresh, and M2-09's zoom/pan/minimap/print
remain tracked separately; the existing popup is not full M2-07 completion.

### Shared saved layout (2026-12-20)

The editor reuses the existing SVG map, scoped properties screen, authenticated
API transport, SQL rowversion, audit transaction and commit-time cache invalidation.
Units/common areas retain their existing records. Separate nonbillable
`LayoutFeatures` store Stairwell, Elevator, Door, Corridor and Wall geometry.
Their composite floor/building FK cannot cross building boundaries.

Only an explicit BuildingManager grant for the target building permits layout
writes. Administrator alone does not qualify. This applies to feature CRUD,
the geometry-only unit endpoint and legacy floor/unit placement routes.
All existing map readers receive the same stored geometry on their next read;
this is not per-user browser storage and does not add push updates/polling.
Occupancy and repair projections retain their existing role filters.

Use Map > Edit floor layout, choose a floor/object, drag it or use arrow keys
(Shift moves ten units), or enter exact X/Y/width/height. Save layout commits
the draft. Cancel restores the saved selection; changing an object/floor asks
before discarding unsaved changes. Feature creation accepts a label, kind and
quarter-turn rotation. Feature deletion confirms shared impact and removes no
unit, lease or billing data. Stale versions return 409 and retain the draft;
cancel/reload is explicit, never an automatic overwrite.

The additive `FloorLayoutFeatures` migration creates one table, checks and an
index. It contains no updates/deletes/reseeding of existing application data.
The explicit Development/Local-only `--seed-layout-features --exit` initializer
adds synthetic examples once and preserves subsequent edits/deletions.
It refuses an unmarked existing feature layout rather than merging blindly.
Existing operational Stairwell/Elevator units remain, without duplicate features.
Overlapping geometry is intentional where doors meet units or walls; the editor
does not apply an invalid blanket nonoverlap rule.

Hosted migration authorization is intentionally unchanged. The new migration
is outside the previously approved hosted batch, so hosted rollout fails closed
until separately reviewed. No hosted application or customer tenant was changed.

### Final shared-layout verification (2026-12-20)

The final SQL-backed selection passed 35/35:

```text
.\scripts\Test-Backend.ps1 -KeepResults -Filter "FullyQualifiedName~SharedLayout|FullyQualifiedName~OnlyAssignedBuildingManagers|FullyQualifiedName~UnitPlacement|FullyQualifiedName~FloorLayout|FullyQualifiedName~UnitStatus"
```

This covers all five feature kinds, shared authorized reads and warm-cache
invalidation, exact building-manager permissions on both new and legacy routes,
wrong-building masking, invalid geometry, missing/stale versions, no-op
concurrency, dependent-floor deletion, geometry-only unit changes and unchanged
role-specific status/privacy. The migration/initializer cases passed in the
earlier run; the five initial access-fixture failures were resolved and the
affected SQL selection rerun successfully, not counted as passes.

Final frontend commands and results:

| Command (from `frontend`) | Result |
|---|---|
| `npm test` | PASS, 243/243 |
| `npm run test:server` | PASS, 11/11 |
| `npm run api:check` | PASS |
| `npm run lint` | PASS |
| `npm run format:check` | PASS |
| `npm run typecheck` | PASS |
| `npm run build` | PASS |

`node --test scripts/api-conventions.test.mjs` passed 39/39.
`node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md`
passed compatibility validation for 124 operations; 40 existing metadata gaps
remain reported, not silently fixed or claimed complete. Backend build/publish
passed with zero warnings and errors.

The session-local Edge runner executed the following Playwright selections
against separately seeded disposable production stacks:

| Selection | Final result |
|---|---|
| `--grep "manager layout drag"` | PASS, 1/1; door selection, bounds-stable drag, save/reload and resident sharing |
| `--grep "M2-02"` | PASS, 1/1; persisted availability, stale edits and role privacy |
| `--grep "sign-in"` | PASS in isolation; scoped detail return and privacy |

The M2-03, map/legend/tooltip/popup/axe and SQL layout/status scenarios also
passed in the preceding run. Its final sign-in scenario failed CSRF
initialization, so that combined run is not reported as fully passing.
The isolated rerun passed. Rate limiting was a possible explanation, not a
confirmed cause; no limiter or CSRF protection was weakened.

Browser verification exposed two actual interaction defects and verified their
fixes. The editor now freezes the SVG viewBox during a drag so expanding bounds
cannot change the coordinate scale beneath the pointer. Door symbols render
above units and have a transparent rectangular editing hit area, so their
unpainted centres cannot pass clicks through to the unit below. Read-only
structural drawings are pointer-transparent, preserving unit popup activation.
Door graphics are conventional door-swing arcs, not navigation arrows.

The final local deployment at `http://localhost:8090/map` serves the tested Next
BUILD_ID `edCiQa7DcAqYV4Cmhn35i`. Readiness returned 200 for both retained review
sites. The additive initializer remained idempotent, with one initialization
marker. Existing SQL container and volumes were retained. Before/after checks:

| Existing data | Rows | Unchanged checksum |
|---|---|---|
| Units | 68 | `1947836288` |
| Leases | 60 | `-905833944` |

Both deployed Edge scripts passed: `m204-deployed-shared-layout.cjs` and
`m204-deployed-smoke.cjs` (session artifacts, not repository dependencies).
The shared-layout check selected a door with a real pointer click, created and
updated a temporary feature to decimal X `75.125`, reloaded the manager page,
verified the same coordinates in a separate resident session with no editing
controls or private occupancy, deleted the feature and verified its removal
after resident reload. The temporary verification feature was removed.
The general smoke checked the horizontal swatch legend, tooltip, keyboard,
popup/focus return, retained filters/URL, second building and 360px viewport.
Map, popup and editor axe audits reported zero violations. The map audit has
26 passing rules and 15 incomplete SVG contrast nodes; incomplete is not an
automated contrast pass. Raw audits and refreshed screenshots remain under
`artifacts/m204-evidence/`.

Manual review:

1. Sign in as the existing demo building manager `mihai` using the existing
   privately supplied demo password; open Map > Edit floor layout.
2. Select a floor and a unit or structural feature. Drag it, use arrow keys,
   or enter exact bounds, then Save layout. Reload to verify persistence.
3. Use a separate private window as resident `ana` with the existing demo
   password. Reload the same building map: saved geometry matches, while
   editing controls and private occupancy remain absent.
4. As manager, try Cancel, quarter-turn rotation and a temporary feature's
   creation/deletion. Do not remove operational unit records for this check.

Disposable test stacks and the temporary native dependency junction were
removed. Only validation-generated tracked NuGet files were restored; task
source changes remain uncommitted on `m2-04-interactive-floor-map`. No push,
pull request, hosted rollout or issue closure occurred.

## Door removal follow-up - 2026-12-20

The final request, "I don't want doors at all", supersedes both door-swing
symbols and the intermediate proposal for editor-only door rectangles.
Doors are removed from viewing maps, the layout editor, creation choices,
frontend types, the API's supported values and future demo initialization.
Stairwells, elevators, corridors and walls remain supported and positionable.

The already-applied `FloorLayoutFeatures` migration remains intact. The new
`20261220171111_RemoveDoorLayoutFeatures` migration deletes only
`LayoutFeatures.Kind = 2`, then changes the SQL check constraint to allow
`0, 1, 3, 4`. Surviving kinds keep their original numbers, so stored corridors
cannot accidentally become a different feature. Both API validation and SQL
reject the retired door value. Downgrading restores the old constraint, not
the deleted door records; this is intentional, targeted data removal.

Validation completed:

| Command or scenario | Result |
|---|---|
| `.\scripts\Test-Backend.ps1 -KeepResults -Filter "FullyQualifiedName~SharedLayout\|FullyQualifiedName~OnlyAssignedBuildingManagers\|FullyQualifiedName~UnitPlacement\|FullyQualifiedName~FloorLayout\|FullyQualifiedName~UnitStatus\|FullyQualifiedName~MigrationSeedTests\|FullyQualifiedName~ApiContractTests"` | Initial run: 73 passed, 2 failed assertions; see correction below. |
| `.\scripts\Test-Backend.ps1 -KeepResults -Filter "FullyQualifiedName~DoorRemovalDeletesOnlyDoorsPreservesOtherDataAndPreventsRecreation\|FullyQualifiedName~SharedLayoutCannotCreateOrConvertFeaturesToRemovedDoorKind"` | Corrected focused rerun: 2/2 PASS. |
| `npm test -- src/floor-layout-editor.test.tsx src/floor-map.test.tsx` | 17/17 PASS. |
| `npm run lint`, `npm run format:check`, `npm run typecheck`, `npm run build` | All PASS. |
| `npm run api:generate` | PASS; generated types contain only the four supported kinds. |
| `node --test scripts/api-conventions.test.mjs` | 39/39 PASS. |
| `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md` | PASS; 124 operations, 40 previously reported metadata gaps remain. |
| Backend Release build, OpenAPI generation and publish | PASS; zero warnings or errors. |
| Isolated Edge `--grep "manager layout drag"` | 1/1 PASS; no doors in API/editor/options, real pointer selection, bounds-stable dragging, persistence, resident sharing and deletion. |
| Deployed `m204-deployed-shared-layout.cjs` | PASS; no doors in API/map/editor/options, decimal save/reload, resident privacy/read-only access, creation/deletion and editor axe. |
| Deployed `m204-deployed-smoke.cjs` | PASS; legend, filters, tooltip, keyboard, popup/focus, second building, 360px viewport and axe. |

The two initial SQL test failures compared JSON serialized from an in-memory
decimal with JSON serialized after SQL's `decimal(18,4)` normalization:
`35.125` versus `35.1250`, and `10` versus `10.0000`. The tests now compare
database-read snapshots consistently. Production formatting and preservation
checks were not weakened. The focused rerun also verifies that a raw SQL insert
of retired kind `2` fails, and that rejected door creation/conversion leaves the
existing feature unchanged. The original 75-case run is not claimed as green.

The updated retained review site is `http://localhost:8090/map`, serving
verified BUILD_ID `uiVsc111BWks3Hx5fPz2P`. The targeted migration removed the
60 saved door records. Before/after checks matched:

| Preserved data | Rows | Unchanged checksum |
|---|---|---|
| Units | 68 | `1947836288` |
| Leases | 60 | `-905833944` |
| Non-door layout features | 32 | `130721993` |

SQL verification found zero remaining door rows. The deployed Aurora map
returns 16 non-door features. The temporary smoke-test feature was deleted.
The SQL container and retained volumes were unchanged; both review sites
(`8090` and the separate `32791` site) returned readiness 200.
Map, popup and editor axe checks reported zero violations; the map's 15
incomplete SVG contrast nodes remain explicitly incomplete, not an automated pass.
Updated screenshots and raw audit reports remain in `artifacts/m204-evidence/`.

To review, refresh Map and open Edit floor layout as the assigned building
manager. No doors or door creation option should appear. Verify the four
remaining feature kinds can still be selected and positioned, save a small
change, then reload in a separate resident window to confirm the same layout
without editing controls or private occupancy.

No hosted deployment, commit, push, pull request or issue closure is included.

## Properties editor interaction correction - 2026-12-20

The engineer confirmed that "modules" means floor-plan objects in the Properties
layout editor, not movable page panels. The original editor required a prior
selection before dragging, remounted its placement SVG when selection changed,
and displayed an unlabelled new-feature draft over existing objects. It also
lacked the map's adjacent hover/focus tooltip.

The first pointer gesture now selects and moves the clicked unit, stairwell,
elevator, corridor or wall. The root SVG retains pointer capture across selection;
an empty new-feature draft no longer intercepts objects. Each object is keyboard
focusable and shows its label, type and geometry beside the pointer or focused
object. Enter/Space selects, arrows move, Shift+arrow moves ten units, and Escape
dismisses details without subsequent pointer movement reopening them. Focus
survives a selected feature moving into its selected drawing layer.

Initial component validation passed while the first-hover assertion still failed
in two isolated browser runs and the deployed-site check. Those failures were
not counted as passes. Direct runtime instrumentation then confirmed native
mouseover/mouseenter delivery, a visible portal tooltip and first-gesture movement
from X `0` to `25.8847`. The remaining initial-hover case was corrected by allowing
pointer movement to establish the hovered object when it appears beneath an
already-positioned pointer. Delayed scrolling retains details only while hit
testing still identifies that same object. A focused regression explicitly covers
movement without a preceding enter event and continued Escape dismissal.

Final verification:

| Command or scenario | Result |
|---|---|
| `npm test -- src/floor-layout-editor.test.tsx src/floor-map.test.tsx src/properties.test.tsx` | 44/44 PASS, including all five object categories, direct drag without auto-save, dirty-discard protection, hover/focus, scroll and keyboard regressions. |
| `npm run lint`, `npm run format:check`, `npm run typecheck`, `npm run build` | All PASS. |
| Isolated production Edge `--grep "manager layout drag"` | 1/1 PASS; first unselected unit/feature hover and drag, no database write before Save, Cancel, save/reload, separate resident sharing and deletion; no page errors. |
| Deployed `m204-deployed-shared-layout.cjs` | PASS; direct hover/drag, keyboard focus/movement, Escape, no auto-save, Cancel, decimal SQL save/reload, resident read-only/privacy, creation/deletion and zero editor axe violations. |
| Deployed `m204-deployed-smoke.cjs` | PASS; horizontal visual legend, map tooltip, filters, popup/focus, second building and 360px viewport; zero map/popup axe violations. |
| Deployed BUILD_ID and readiness | Exact match: `7ouvu8sAac-22DzMX2yZG`; both retained sites `8090` and `32791` returned 200. |

The map audit retains 15 incomplete SVG contrast nodes; they are not claimed as
an automated contrast pass. The earlier manual palette checks remain applicable.
Deployment preserved all 68 units, 60 leases and 32 non-door features with the
same checksums recorded above. No doors were recreated, and the temporary
verification feature was removed. The isolated stack/volumes and dependency
junction were removed.

The correction changes only frontend interaction and its tests/documentation.
API contracts, SQL schema, rowversion concurrency, building-manager authorization,
cache behavior, authentication and threat-model boundaries remain unchanged.
No commit, push, PR, hosted deployment or issue closure occurred.

Review at
`http://localhost:8090/properties?buildingId=53000000-0000-0000-0000-000000000001#floor-layout-editor`.
Refresh as building manager `mihai`, hover an object, drag it directly, then
choose Save layout. Reload the map in a separate resident window to check the
shared saved geometry. Cancel discards unsaved movement.

## Standard-map editing and compact squares - 2026-12-20

The latest review supersedes the separate Properties editor and its review URL.
Open `http://localhost:8090/map`, choose a floor, and use **Edit floor layout**.
The standard map itself becomes movable; no navigation or second preview occurs.
The shared legend, colors, labels, selected floor and rendering scale remain.
Units open the normal popup only outside Edit mode. Status filtering temporarily
shows all objects for placement, then resumes its prior value.

Drag, keyboard movement, exact fields, Save and Cancel reuse the validated
placement controller and existing SQL-backed API. Pending saves disable floor
changes and finishing; unsaved changes require confirmation before either.
Same-building refresh retains the loaded map, so Save does not exit Edit mode.
Only the assigned building manager receives the toggle; residents still see the
ordinary read-only map. Properties retains its inventory and management forms,
not a duplicate placement editor.

The standalone desktop SVG uses 85% of the available width with a 20rem height
limit, reducing oversized squares without changing saved coordinates or physical
area. At 600px and below it uses full width. Dashboard and inventory maps retain
their existing sizing. Viewing and editing use the same SVG class and shared
unit-drawing component, so scale, status colors and labels cannot diverge.

The first isolated run passed three scenarios and exposed a finish-mode
transition defect in the fourth: after reloading, finishing Edit mode showed all
eight floors rather than retaining the edited floor. The map now remembers that
floor. A focused regression covers this transition together with restoring the
previous status filter; the failed run is not counted as a pass.

Source verification:

```text
npm test -- src/floor-layout-editor.test.tsx src/floor-map.test.tsx src/properties.test.tsx src/App.test.tsx src/permissions.test.tsx
npm run lint
npm run format:check
npm run typecheck
npm run build
```

PASS: 150/150 tests, lint, formatting, TypeScript and production build.
The added cases verify one map drawing, selected-floor/color/scale preservation,
immediate movement without a SQL write, protected exit, normal popup restoration,
and all-floors-to-edited-floor transition. The test environment's missing native
dialog methods use the same mock pattern as existing popup tests; the real
browser verifies actual native dialogs.

Both deployed browser scripts passed against verified BUILD_ID
`Fz-O7t2hGU-Fby2p01cXO`. The shared-layout script verifies the unchanged `/map`
URL, one editable drawing and equal pre/post-toggle bounds and colors, then direct
hover/drag, keyboard, Cancel, SQL save/reload, separate resident sharing/privacy
and temporary-feature cleanup. The general smoke verifies the horizontal legend,
filters, pointer tooltip, popup focus, second building and 360px layout.
Editor, map and popup axe report zero violations; the existing map contrast
finding remains incomplete and is not described as an automated pass.

Updated screenshots were inspected:
`artifacts/m204-evidence/deployed-manager-layout-editor.png` and
`deployed-floor-map.png`. The retained SQL container, 68 units, 60 leases and
32 non-door features were preserved with their prior checksums. Both retained
sites returned readiness 200. No API/schema, authentication, cache-policy,
data-model or threat-model boundary changed. No commit, push, PR or hosted
deployment is included.

Final isolated production Edge rerun (`--grep "M2-04"`): **4/4 PASS**.
This includes in-place direct editing and SQL/resident persistence, compact
desktop sizing and equal mode-toggle dimensions, legend/filters/tooltips/native
popup/axe, live layout/status updates, and sign-in/scoped not-found/privacy.
The retained-floor transition passes after reload. The disposable stack and
volumes and temporary dependency junction were removed; the retained review
application remains running for inspection. Issue #19 stays open.

## Final administrator permission and publication verification (2026-12-20)

The final user clarification replaces the earlier manager-only layout rule:
an Administrator can edit layouts globally; a BuildingManager can edit only
their assigned buildings. Residents, technicians and other-building managers
remain read-only. The API reuses `RequirePropertyEditorAsync`, and the standard
map reuses the existing administrator/manager UI permission helper. Legacy
floor/unit layout mutations follow the same rule. Unit availability, lease
operations and repair-transition overrides retain their separate manager gates.

The first pre-publication full backend run passed **421/424**, with three
administrator layout/lifecycle failures. Those tests were not weakened: the
final permission clarification restored administrator access, and the complete
SQL-backed suite was rerun. Final backend result: **429/429 PASS**.
Additional role-parametrized cases exercise every supported structural kind,
shared-reader cache refresh, geometry-only updates, private occupancy and stale
versions as both Administrator and BuildingManager.

| Executed validation | Result |
|---|---|
| `npm test` | PASS: 257/257 component tests in 16 files. |
| `npm run test:server` | PASS: 11/11 server tests. |
| `npm run lint` | PASS, zero permitted warnings. |
| `npm run format:check` | PASS, including the administrator browser scenario. |
| `npm run typecheck` | PASS. |
| `npm run api:check` | PASS: generated client matches the snapshot. |
| `npm run build` | PASS: final production bundle. |
| `dotnet format whitespace` with `--verify-no-changes --no-restore --include` for all changed C# files, separately for backend and backend.Tests | PASS; touched files normalized by the existing formatter. |
| `dotnet publish backend/backend.csproj --configuration Release --no-restore -p:RunAnalyzersDuringBuild=true --output artifacts/m204-backend-publish` | PASS. |
| `.\scripts\Test-Backend.ps1 -KeepResults` | PASS: 429/429, full suite, 26.0255 minutes. |
| `node --test scripts/api-conventions.test.mjs` | PASS: 39/39. |
| `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md` | PASS: 124 operations, 40 pre-existing metadata gaps retained. |
| Session helper `m204-browser-validation.ps1 -Scenario M2-04`, running the committed Playwright scenarios with installed Edge | PASS: 5/5 isolated production-browser scenarios. |

The additional administrator browser scenario is not a simulated role toggle: the new
administrator case signs in as the synthetic Administrator account with no
building-manager assignment. It directly drags objects, saves a stairwell,
updates its decimal position, reloads, verifies a separate resident sees the
same geometry without edit controls, then deletes the temporary feature.
The other cases retain manager, native popup, tooltip, legend, filters, live
layout/status, scoped-not-found, sign-in-return and privacy coverage.

Final retained deployment at `http://localhost:8090/map` reports BUILD_ID
`Wq03DDGRiS1TazxaUkVAu`, matching the source production bundle. The deploy helper
preserved the SQL container and key/data volumes, with identical before/after
checksums for **68 units, 60 leases and 33 non-door features**, and zero Door
rows. These are the final deployment's own baseline counts, not a claim that
no other activity occurred between earlier runs.

The deployed shared-layout browser script passed separately as manager and
administrator, including first-gesture drag, unsaved-draft isolation, Cancel,
keyboard focus/movement, Escape, decimal save/reload, resident sharing/privacy,
feature deletion and temporary-feature cleanup. The general deployed smoke
passed at desktop and 360px widths. Map/editor/popup axe violations are zero;
the map still has **15 incomplete contrast nodes**, not an automated contrast
pass. The isolated browser stack, its volumes and its exact dependency junction
were removed. The retained review app remains running.

The publication branch is `m2-04-interactive-floor-map`, linked to issue #19
through GitHub's linked-branch API and based on refreshed `preview`
`91a2d6fa87dc194888cdc5ef7576a6903c8d4b37`; `main` remains
`d6d2cd42d320769a2423d2a514f62be58f082e39`. Publication targets `preview`,
with no direct push to either integration branch, hosted rollout, merge or
issue closure. Final publication/time details are recorded on the issue and PR.

## In-map unit creation follow-up (2026-12-20)

Edit floor layout now includes Add unit for Administrator and the assigned
BuildingManager. The same map previews the new unit/common area, including
keyboard/drag placement and exact geometry. Classification and physical area
reuse the Properties fields. Only explicit Save creates a database row.
The returned unit remains selected until map refresh, and subsequent Save uses
the geometry-only endpoint rather than repeating creation.

Regression checks cover both roles, the selected floor, no write before Save,
shared-area type/room omission, failed-save field retention, Cancel/discard
protection, delayed refresh without duplicate rectangles, and cancellation back
to the latest successfully saved position. A fresh server map supersedes the
temporary returned-unit cache, including when another editor removed the unit
before its first refreshed map read; the regression prevents a ghost unit.
Properties' existing creation forms
are now visible to administrators; availability remains manager-only.
Residents, technicians and other-building managers retain their existing denial.

| Executed validation for this follow-up | Result |
|---|---|
| `npm test` | PASS: 265/265 component tests in 16 files, including 27 layout-editor tests. |
| `npm run test:server` | PASS: 11/11 server tests. |
| `npm run lint` | PASS with zero permitted warnings. |
| `npm run format:check` | PASS. |
| `npm run typecheck` | PASS. |
| `npm run api:check` | PASS: existing generated API client unchanged. |
| `npm run build` | PASS: clean production frontend build `o9wt2Xc0ZRykyWFnuTGmJ`. |
| Session-local production Edge runner, `-Scenario 'M2-04'` | PASS: 7/7 scenarios against the final build, no retries or skipped scenarios. |
| `m204-deployed-add-unit.cjs` | PASS: both manager and administrator on the retained app; required fields, keyboard preview, Cancel and Properties access; retained units unchanged. |

The first validation caught an invalid testing-library selector option, an
unused extracted type import and synchronous refresh state inside an effect.
All three were corrected before the successful full validation above; no lint
suppression or dependency change was introduced. The unrelated existing audit
test still emits a React act warning, without a failed test.

The first browser run caught two incorrect selectors in the new scenarios.
After correction, both new scenarios passed, but the expanded suite exceeded
the production ten-sign-ins-per-minute limiter before the last existing case.
The fixture now spaces sign-ins 6.5 seconds apart; no application limiter was
changed. All seven scenarios subsequently passed. The new scenarios verify
second-floor creation, required fields, decimal geometry, zero-room Storage,
a successful 201 create followed by a 200 geometry update without a duplicate,
reload and separate resident visibility/read-only access, then remove only
their own synthetic unused unit.

The temporary Windows dependency junction interfered with Docker's package
resolution during the final build. Removing the junction resolved that error;
clearing the interrupted generated build output resolved a subsequent Turbopack
panic. The normal `npm run build` then passed without dependency or
build-configuration changes. The retained-site smoke initially omitted the
encrypted secret-store path; using the explicit existing store path, as the
deployment helper does, completed both role checks without printing credentials.

Only the retained frontend was recreated. Readiness returned 200 at
`http://localhost:8090/map`; backend and SQL container IDs stayed unchanged,
as did the row counts and checksums for 68 units, 60 leases and 33 layout
features. No retained database write, migration or reseed was performed by the
deployment or smoke. Screenshots are
`artifacts/m204-evidence/in-map-add-unit-mihai.png` and
`artifacts/m204-evidence/in-map-add-unit-radu.png`.
This follow-up is uncommitted and unpushed on `m2-04-interactive-floor-map`;
the existing PR contains only the earlier published commit.

Architecture review: the existing unit-creation and geometry-only API contracts,
Units columns/relationships and data dictionary remain unchanged. No endpoint,
OpenAPI regeneration, database migration, authentication mechanism or service
boundary is introduced. Feature, rendering, authorization/threat and data-model
clarifications accompany this UI change. The prior 429-test backend result is
historical baseline evidence, not a rerun for this frontend-only follow-up.

## All-object overlap prevention (2026-12-20)

The engineer selected prevention for all same-floor objects, including walls
and corridors, with touching edges allowed. `LayoutRules` checks strict
rectangle intersection across Units/common areas and LayoutFeatures at the
existing four-decimal SQL scale. Every geometry writer takes the existing
building update lock before reading/checking/writing and commits through
Changes. Legacy unit writes take the building lock before their unit lock.
Creates, moves, resizes and floor changes cannot introduce overlap; failures
return safe correlated 409 `layout_overlap` without partial geometry.
The lock serializes same-building writers across API instances, including
inserts into an empty floor. No schema migration or SQL exclusion constraint
is added; privileged direct SQL remains outside the application rule.

The standard map warns about overlapping drafts and disables only Save.
Moving, resizing and correcting a draft remain available; submission itself
also refuses an overlap. Fixed-point comparison avoids false intersections
from decimal addition. Typed self-exclusion keeps a feature and a unit with
the same GUID distinct. Existing saved overlaps are not moved or deleted;
legacy metadata-only unit edits do not require geometry repair.

Validation:

| Command / check | Result |
|---|---|
| `npm test -- --run` | 278/278 frontend tests PASS |
| Final focused `vitest run` for editor, ActionForm and rectangle helper | 44/44 PASS, including 31 editor tests |
| `npm run lint`, `npm run format:check`, `npm run typecheck` | PASS |
| `npm run build`, `npm run api:check` | PASS |
| `scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~LayoutOverlap\|FullyQualifiedName~LayoutFeature\|FullyQualifiedName~UnitPlacement\|FullyQualifiedName~PropertyInventory'` | 27/27 PASS |
| `scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~LayoutOverlap\|FullyQualifiedName~UnitStatus'` | 26/26 PASS; combined runs cover 48 unique SQL-backed tests |
| `node --test scripts/api-conventions.test.mjs` | 39/39 PASS |
| `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md` | PASS; 124 operations, 40 pre-existing/unresolved success-metadata gaps |

The seven new SQL-backed cases cover both writer roles; every object kind
as an obstacle to both units and features; touching edges/corners;
containment/resize/move and floor-change rejection; no-op self-exclusion;
decimal rounding; a unit and feature sharing a GUID; metadata-only edits of
old overlapping layouts; concurrent unit/feature creation; two units racing
for one position; and opposite-direction concurrent floor moves.
Existing rowversion, authorization, shared cache and unit-status tests remain
in the targeted suites. This is not a rerun of the historical full backend suite.

Architecture/spec/API/data-dictionary/threat-model updates describe the new
application invariant. Existing database and cache ADRs keep their status and
technology/policy choices; no additional architecture decision is introduced.
Earlier validation sections remain historical evidence rather than being
overwritten.

Final production build `-OA_xRNXHMGUyg4l9E1o_` passed **7/7 installed Edge
scenarios**, without retries or skips, against a uniquely named disposable
SQL/backend/frontend fixture. Both roles proved blocked overlapping drafts,
valid correction, unit creation/positioning, database persistence and shared
read-only resident access. Tooltip, popup, keyboard, legend, accessibility,
privacy and scope-denial regressions also passed. The fixture and its SQL/key
volumes were removed after validation.

Completed 2026-12-21 UTC: deployed this tested frontend and backend to
`http://localhost:8090/map`, without running migrations or reseeding.
Before/after counts and checksums were identical for **69 Units, 60 Leases
and 33 LayoutFeatures**, and the retained SQL container ID was unchanged.
Readiness returned 200 on both retained 8090 and unrelated M2-03 32791.
The retained manager and administrator smoke proved disabled Save for an
overlapping draft, enabled Save after free placement, and actual API
409 `layout_overlap` rejection. Its map reads confirmed unchanged saved
units/features; no successful geometry write was made by this smoke.
Screenshots are `artifacts/m204-evidence/overlap-feedback-mihai.png` and
`artifacts/m204-evidence/overlap-feedback-radu.png`.

Temporary native dependency junctions and generated tracked restore metadata
were cleaned up; shared dependencies and unrelated running services were
preserved. The branch remains `m2-04-interactive-floor-map`, HEAD
`899990b1df2e391bee6b9de6b18c29fcfd1283de`. The Add unit and overlap
follow-ups remain uncommitted/unpushed; existing PR 360 remains OPEN at its
original published commit.

## Whole-floor draft and stable snapping follow-up (2026-12-21)

This section supersedes the earlier per-object save/discard behavior. The user
approved one floor-wide draft with Save/Cancel, grid/edge snapping and Alt-drag
to bypass snapping. Switching selected objects now retains all pending edits
without a discard prompt. Cancel, leaving the floor and finishing editing protect
the whole draft instead. No doors were reintroduced.

The editing canvas and pointer-to-map transform remain fixed during a gesture,
so moving an object does not rescale its neighbors or change drag sensitivity.
A 10-unit grid, non-scaling object outlines, blue selection and dashed red
collision outlines expose boundaries. Fit floor and More canvas space are
explicit operations. Exact numeric/keyboard positioning does not snap.
Overlap blocks the final Save, not moving through an intermediate position.

`PUT /api/v1/buildings/{id}/floors/{floorId}/layout` saves the changed units,
features, additions and staged feature removals in one transaction. Validation
uses the final arrangement, allowing position swaps. The existing building lock
serializes legacy and batch writers; rowversions prevent stale writes.
Rejected saves roll back geometry, additions, removals and audit records.
Existing unrelated overlapping pairs do not prevent repairing another object.
Null/duplicate/empty/oversized changes and cross-floor references are rejected.
Legacy unit geometry remains editable without requiring new-unit classification.
Incomplete new objects block Save even when another object is selected.
An unsaved new unit can be removed without losing other draft edits.

| Validation | Final result |
|---|---|
| `npm test` | 270/270 PASS; includes 19 whole-floor editor, 9 overlap and 4 snapping tests |
| `npm run lint`, `npm run typecheck`, `npm run format:check`, `npm run build` | PASS |
| `npm run test:server` | 11/11 PASS |
| `npm run api:check` | PASS |
| `scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~FloorDraft\|FullyQualifiedName~LayoutOverlap\|FullyQualifiedName~LayoutFeature\|FullyQualifiedName~UnitPlacement\|FullyQualifiedName~FloorLayout\|FullyQualifiedName~ApiContractTests'` | 43/43 SQL-backed tests PASS |
| `node --test scripts/api-conventions.test.mjs` | 39/39 PASS |
| `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md` | PASS; 125 operations, 40 existing/unresolved metadata gaps |
| Production Edge, `M2-04` scenarios | 8/8 PASS, no retries or skipped cases |

The earlier per-object editor tests were replaced with whole-floor behaviors;
the lower frontend total is not an omitted test run. One existing unrelated
audit-test React `act(...)` warning remains. The API checker initially ran in
the minimal Node container without Git; rerunning on the Git-enabled host
passed all 39 cases. Two original SQL fixture placements overlapped seeded
units under the new rule; their source floor is now explicitly empty, retaining
the original persistence, floor-transfer, status and cache assertions.

Browser evidence covers manager/admin creation and shared resident visibility,
multi-object swaps without dialogs, grid snap, Alt bypass, edge snap, exact
stationary-object bounds and unchanged viewBox during and after dragging,
database reload persistence, tooltips, detail popup, keyboard use, axe
accessibility, privacy and scope denial. The stationary-object assertion first
selects the moving object so deselection's thicker-outline change is not
mistaken for canvas rescaling. Evidence:
`artifacts/m204-browser-report-M2-04.json` and
`artifacts/m204-browser/interactive-floor-map-M2-0-9453f-g-never-rescales-the-canvas/floor-draft-grid-and-borders.png`.
The isolated SQL/key volumes were removed after the run.

Deployed verified build `iHdBnevWoWM30LJWfjjFf` to
`http://localhost:8090/map`; the running container BUILD_ID matches the tested
bundle. No migration or reseeding ran. Fresh before/after checks were identical:
Units 69 / checksum -498722441; Leases 60 / -905833944; LayoutFeatures 33 /
-690770009. The SQL container was unchanged and both 8090 and unrelated 32791
returned readiness 200. This is a fresh baseline, not a claim that data stayed
unchanged between earlier work intervals.

Retained-site browser checks for both editor roles moved two units locally,
switched selection with zero dialogs, verified both edits remained and Save was
enabled, then cancelled the whole draft and compared saved geometry exactly.
No successful layout writes were made by this smoke. Screenshots:
`artifacts/m204-evidence/floor-draft-mihai.png` and
`artifacts/m204-evidence/floor-draft-radu.png`.

All follow-up changes remain uncommitted/unpushed on the existing topic branch.
PR 360 is unchanged; neither the issue nor its board item is marked complete.
