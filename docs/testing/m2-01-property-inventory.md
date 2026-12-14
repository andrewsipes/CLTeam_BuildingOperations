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

### Building-status correction verified 2026-12-13

The engineer clarified that building status has exactly two choices: Active
and Inactive. The initial free-text implementation above is superseded.

| Check | Result |
|---|---|
| `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~PropertyInventory\|FullyQualifiedName~MigrationSeedTests\|FullyQualifiedName~ApiContract'` | PASS, 45 targeted SQL-backed tests, including both choices, rejected states, direct-SQL constraints, old-client preservation and retained-data upgrades |
| `npm test`, `npm run test:server` on pinned Node 24 | PASS, 160/160 and 5/5 |
| `npm run lint`, `npm run format:check`, `npm run typecheck`, `npm run build`, `npm run api:check` | PASS; OpenAPI and client regenerated |
| `.\scripts\Test-MigrationPolicy.ps1 -BaseRef origin/preview` | PASS, 12 migrations; integrated history unchanged |
| Local `status-dropdown` backend/frontend images and readiness | PASS at `http://localhost:8090`; all services healthy |
| Real Edge on the updated local deployment | PASS, create/edit controls contain exactly Active and Inactive; save each state and fully reload; original Active state restored |

The local upgrade applied `20261213200857_BuildingStatusOptions` without
wiping or reseeding. A checksum-verified COPY_ONLY backup was retained first.
Pre/post-migration row counts and checksums matched for units, statements,
statement lines, repairs and credentials, plus unchanged building metadata.
All four existing logins/roles still passed. Aurora is Active and Cedar is
Inactive. Screenshots are local at
`artifacts\m2-01-browser\m2-status-active.png` and
`artifacts\m2-01-browser\m2-status-inactive.png`. Reviewable synthetic-data
screenshots are also included for [Active](evidence/m2-01/building-status-active.png)
and [Inactive](evidence/m2-01/building-status-inactive.png). Native dropdown
keyboard arrow selection was verified in Edge before PR preparation.
These corrections are locally verified, not a Preview/Main integration claim.

## Manual acceptance cases

Seed a fresh authorized disposable stack using the existing
[seed runbook](../architecture/migrations-and-seed.md); use its privately supplied
demo password. Do not put credentials in screenshots or evidence.

| Case | Action | Expected result |
|---|---|---|
| Building create/edit | As Radu, open Create building; confirm Status is a dropdown containing exactly Active and Inactive. Create an Inactive synthetic building. As Mihai, edit a managed building, switch status to Active, then reload and reopen its edit form. | Only the two approved choices are offered. The saved choice remains selected after reload. A manager cannot create a building; status does not rewrite unit occupancy/repair state. |
| Floor level/label | Add level -2 labelled `Lower basement`; change its label and level; reload. | Level/label persist. Duplicate levels within one building are rejected. An empty unused floor can be deleted. |
| Four unit types | On a managed floor, add Apartment (3 rooms), Commercial (2), Storage (0), Parking (0), with distinct labels and positive m² areas. | Correct type, room count, area and floor display after reload. Zero displays as zero, not missing. |
| Unit editing | Edit a new unit's number/type/rooms/area and move it to another floor of the same building. | Updated inventory and map display the saved values. A floor from another building is rejected by the API. |
| Common areas | Enable Shared space and add Stairwell, Basement, Elevator, Roof and `Laundry room`; edit a label/area/floor. | Type/room controls are hidden; API stores null for both. Labels and other fields persist. Common areas remain valid repair locations. |
| Validation | Submit blank or `Under refurbishment` building status through POST and PUT; also try contact over 200 characters, type outside the four options, negative/fractional/over-1000 rooms, or non-positive area. | HTTP 400 validation rejects unsupported states; the UI has no free-text status control. No invalid row is saved. Direct SQL also rejects unknown/case/padding variants. |
| History protection | Try converting a referenced seeded unit into a common area, or deleting a referenced unit/nonempty floor. Delete only a newly created unused unit. | Referenced changes return conflict; unused delete succeeds. Existing history is not removed. |
| Authorization | Sign in as Ana or Ioana and visit property management directly; test a scoped manager against another building through the API. | No property mutation access or data leakage. Allowed repair/map functionality remains separate. |
| Seed contents | As staff, inspect both buildings, basement/roof levels and unit inventory. | Aurora Active and Cedar Inactive, two contacts, 54 apartments plus two each of Commercial/Storage/Parking, eight common areas, 60 non-common room counts, Aurora 4B unchanged; billing fixtures remain 720 statements. |
| Seed repeat/upgrade | Rerun identical seed after changing a demo repair. Separately test an old version-1 fixture, original v2 fixture and previous-schema upgrade. | Repeat seed preserves changes/passwords. Version 1 is refused. Original v2 Cedar is migrated only with its matching marker. Unknown business statuses stop for explicit classification; retained rows/history are preserved. |

The migration adds four columns without dropping business data. A downgrade
drops those columns and their recorded metadata; it is not a data-recovery plan.
M2-02 derived states and M2-03 through M2-09 map/detail/accessibility features
are separate tasks, not acceptance claims for M2-01.

## CI migration regression (2026-12-13)

The initial status-correction PR run passed 294 of 295 backend tests. Its
audit-history migration test rolled back to the schema preceding
`StructuredAuditRecords`, then incorrectly applied every later migration.
Recreating the inventory columns also recreated the intentionally unclassified
legacy building status, so `BuildingStatusOptions` correctly refused that
unclassified upgrade.

The audit regression now migrates to the exact `StructuredAuditRecords`
boundary and asserts that it is the last applied migration before checking
the retained legacy audit fields. Production migrations, status constraints
and data are unchanged. `MigrationSeedTests` continues to verify the complete
upgrade path, explicit status classification, retained business history and
seed-marker safeguards.

Verification against separately named disposable SQL databases:

- The original focused audit test reproduced the same SQL classification
  exception before the fix.
- `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~AuditMigrationPreservesLegacyRecordsWithoutInventingHistoricalFields|FullyQualifiedName~MigrationSeedTests'`
  passed all 8 tests after the fix.

## Preview conflict resolution (2026-12-14)

PR 330 incorporates preview `cf30ad8dbf26c56dbfa3315411032a28a6826b6e`
without rewriting the feature branch. Main was rechecked at
`aab77de6d2835ee912275f60838b47f1be38e484`. The separate M3-02 ownership
implementation is not included.

The two conflicts were migration-boundary tests. The legacy audit test now
checks the exact StructuredAuditRecords boundary, then the exact
HybridAuditCapture boundary: zero capture triggers before the hybrid migration,
11 afterward, with the original audit row and unknown historical fields
preserved. The integrity test checks both valid and rejected upgrades at the
exact IntegrityConstraints boundary, including rollback on failure. Neither
test applies unrelated later inventory/status migrations to deliberately
unclassified historical fixtures.

No production migration, status option, UI behavior, schema, API contract,
authorization rule, or architecture decision is changed by the conflict
resolution. The merged model retains both inventory metadata and hybrid-audit
configuration. Full retained-data upgrades remain covered by MigrationSeedTests.

Verification of the combined branch:

| Check | Result |
|---|---|
| `.\scripts\Test-Backend.ps1 -KeepResults` | PASS, 303/303 against isolated SQL, including both resolved migration tests, hybrid audit, inventory, status upgrades and seed preservation |
| `npm test`, `npm run test:server` | PASS, 160/160 UI tests and 5/5 server/proxy tests |
| `npm run api:check`, `npm run lint`, `npm run format:check`, `npm run typecheck`, `npm run build` | PASS on pinned Node 24 using the resolved Git tree with Linux line endings and cached locked dependencies |
| `node --test scripts/api-conventions.test.mjs` | PASS, 36/36 |
| `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/pr330-api-conventions.md` | PASS; 51 existing success-metadata gaps retained, not claimed fixed |
| `.\scripts\Test-MigrationPolicy.ps1 -BaseRef origin/preview` | PASS, 13 migrations; integrated migration files unchanged |

The initial container frontend build followed an existing Windows dependency
junction outside the worktree. The final validation used an isolated Linux copy
without changing that shared junction or installing dependencies. No visible UI
change, new screenshot, database reset, or redeployment is part of this repair.
Logs and retained SQL TRX evidence remain under local `artifacts/`.
