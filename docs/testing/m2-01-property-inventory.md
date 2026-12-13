# M2-01 property inventory validation

Part of [M2-01 (#16)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/16).
Read with the [dated specification](../specs/m2-properties-and-floor-maps.md).
Use synthetic data and a separately named disposable database/stack. Do not
wipe or redeploy an existing shared instance to run these checks.

## Automated checks

From the repository root with Rancher Desktop running:

```powershell
.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~PropertyInventory|FullyQualifiedName~MigrationSeedTests|FullyQualifiedName~IntegrityMigration'
.\scripts\Test-MigrationPolicy.ps1 -BaseRef origin/preview
.\scripts\Test-Backend.ps1 -KeepResults
```

From `frontend`, using the repository's supported Node/npm setup:

```powershell
npm run lint
npm run format:check
npm run typecheck
npm test
npm run test:server
npm run build
npm run api:check
```

For matching **locally built** versioned images, the existing isolated smoke
runner provisions/migrates/seeds its own disposable project, checks inventory,
and replays maintenance and billing twice:

```powershell
.\scripts\Test-PublishedImages.ps1 -ImagePrefix <local-image-prefix> -Tag <local-tag> -LocalImages
```

The automatic tests check all types, zero rooms, common-area CRUD, scoped
authorization, invalid metadata, ownership conversion guards, safe audit
snapshots, cache invalidation, old-client update preservation, linked historical
data after schema upgrade, all seed fields, repeatability and refusal to
overwrite an earlier demo fixture. Existing lifecycle tests cover referenced
and stale-version deletion.

## Local verification recorded 2026-12-13

These results were recorded for the `m2-01-building-management` worktree
before publication, not for a Preview deployment or remote CI run.

| Check | Result |
|---|---|
| Complete isolated SQL suite, `.\scripts\Test-Backend.ps1 -KeepResults` | PASS, 287/287 tests |
| Frontend `npm test` and `npm run test:server` | PASS, 159/159 and 5/5, using the pinned Node 24 container |
| `npm run lint`, `npm run format:check`, `npm run typecheck`, `npm run build`, `npm run api:check` | PASS on the pinned Node 24 runtime |
| `.\scripts\Test-MigrationPolicy.ps1 -BaseRef origin/preview` | PASS, integrated migration history unchanged |
| `.\scripts\Test-PublishedImages.ps1 -ImagePrefix m2-01-local -Tag verification -LocalImages` | PASS, expanded seed and both signature scenarios twice |
| Real headless Edge against a separate disposable stack | PASS, login, seeded inventory, building create/edit, all four unit types, zero rooms, common-area creation, unit editing/deletion and full reload persistence |

The image runner distinguishes first creation (`201`) from explicit `-Replay`
(`200`) for billing/payment; both paths retain the duplicate-prevention checks.
Browser screenshots are local evidence under `artifacts\m2-01-browser`.
All disposable stacks were removed; these isolated checks did not redeploy the
existing shared stack.

### Subsequent requested local deployment

After isolated verification, the engineer separately requested resetting the
local database and redeploying this feature. A checksum-verified COPY_ONLY
backup was retained before resetting only `BuildingOperations`; the SQL and
key volumes were preserved. The verified M2-01 images were deployed locally,
the inventory migration was applied, and demo seed v2 was verified: two
buildings, 60 non-common units, eight common areas and 720 statements.

The website readiness endpoint and all three services were healthy. Sign-in,
authenticated identity, expected role and logout passed for all four seeded
accounts. Authenticated API checks confirmed building contact/status, all four
unit types, zero-room values and common-area metadata. No passwords were
included in source or evidence. This local deployment does not claim that the
feature has been integrated into `preview` or `main`.

## Manual acceptance cases

Seed a fresh authorized disposable stack using the existing
[seed runbook](../architecture/migrations-and-seed.md); use its privately supplied
demo password. Do not put credentials in screenshots or evidence.

| Case | Action | Expected result |
|---|---|---|
| Building create/edit | As Radu, create a synthetic building with name/address/contact/status. As Mihai, edit a managed demo building's contact/status, then reload. | All four fields persist and display. A manager cannot create a building; changing status does not rewrite unit occupancy/repair state. |
| Floor level/label | Add level -2 labelled `Lower basement`; change its label and level; reload. | Level/label persist. Duplicate levels within one building are rejected. An empty unused floor can be deleted. |
| Four unit types | On a managed floor, add Apartment (3 rooms), Commercial (2), Storage (0), Parking (0), with distinct labels and positive m² areas. | Correct type, room count, area and floor display after reload. Zero displays as zero, not missing. |
| Unit editing | Edit a new unit's number/type/rooms/area and move it to another floor of the same building. | Updated inventory and map display the saved values. A floor from another building is rejected by the API. |
| Common areas | Enable Shared space and add Stairwell, Basement, Elevator, Roof and `Laundry room`; edit a label/area/floor. | Type/room controls are hidden; API stores null for both. Labels and other fields persist. Common areas remain valid repair locations. |
| Validation | Try blank supplied status, contact over 200 characters, type outside the four options, negative/fractional/over-1000 rooms, or non-positive area. | UI constraints and/or HTTP 400 validation reject the input; no invalid row is saved. |
| History protection | Try converting a referenced seeded unit into a common area, or deleting a referenced unit/nonempty floor. Delete only a newly created unused unit. | Referenced changes return conflict; unused delete succeeds. Existing history is not removed. |
| Authorization | Sign in as Ana or Ioana and visit property management directly; test a scoped manager against another building through the API. | No property mutation access or data leakage. Allowed repair/map functionality remains separate. |
| Seed contents | As staff, inspect both buildings, basement/roof levels and unit inventory. | Two contacts/statuses, 54 apartments plus two each of Commercial/Storage/Parking, eight common areas, 60 non-common room counts, Aurora 4B unchanged; billing fixtures remain 720 statements. |
| Seed repeat/upgrade | Rerun identical seed after changing a demo repair. Separately test an old version-1 fixture and the previous-schema upgrade test. | Current seed is a no-op and retains changes/passwords. Old fixture is explicitly refused. Schema migration preserves retained rows and marks unknown metadata instead of guessing. |

The migration adds four columns without dropping business data. A downgrade
drops those columns and their recorded metadata; it is not a data-recovery plan.
M2-02 derived states and M2-03 through M2-09 map/detail/accessibility features
are separate tasks, not acceptance claims for M2-01.
