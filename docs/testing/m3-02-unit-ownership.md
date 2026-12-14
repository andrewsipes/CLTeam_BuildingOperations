# M3-02 unit ownership verification

Requirement: [#26](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/26).
Implementation branch: `m3-02-unit-ownership`; saved separately on
`m3-02-unit-ownership-saved` at the engineer's subsequent request.
The initial implementation did not include a PR, deployment, database reset,
issue closure, or Done transition. See the integration/deployment update below
for subsequent verification.

## Automated cases

Run from the repository root:

```powershell
.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~Ownership|FullyQualifiedName~MigrationSeedTests'
```

`backend.Tests/OwnershipTests.cs` exercises real SQL and HTTP:

1. Two owners can hold one unit during overlapping dates, including a person
   without an account. Creation Location resolves; list paging is stable.
2. A closed interval can become open-ended; the new row version is returned,
   stale writes fail with 409 `concurrent_change`, and audit success is not
   duplicated. Existing ownership history remains.
3. Missing owner/start returns 400. Default start, equal dates, and reversed
   dates return 422 `invalid_dates`; failed writes do not alter records or add
   success audit entries. Rejected date updates leave the version unchanged.
4. Residents see only their own rows. Other-building managers, technicians,
   and anonymous callers cannot read the detail. Only assigned managers write;
   cross-building people and nonexistent people cannot be linked.
5. A current owner without a lease gets their owned unit through existing
   resident-unit access. Ended-on-today, future, unrelated, and wrong-building-role
   relationships do not grant current access; existing tenant access is retained.

`MigrationSeedTests` verifies reproducible ownership data and repeat-run safety,
alongside existing migration, business-data preservation, and credential checks.

From `frontend`, run:

```powershell
npm run api:check
npm run lint
npm run format:check
npm run typecheck
npm test
npm run test:server
npm run build
```

`src/ownership.test.tsx` covers selected unit/person payloads, required start and
optional end controls, co-owner/history rendering, versioned open-ended updates,
shared-unit history, loading/error/empty distinctions, and resident read-only UI.
Mock UI tests do not replace real-SQL authorization tests or a live-browser check.

## Initial verified results (2026-12-14)

- `.\scripts\Test-Backend.ps1 -KeepResults`: 283/284 passed. The only failure
  was the OpenAPI snapshot copied into the test output before regeneration.
  Rebuilding the API-contract tests with the final snapshot passed 18/18.
- `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~Ownership|FullyQualifiedName~MigrationSeedTests|FullyQualifiedName~ApiContractTests'`:
  final combined SQL-backed run passed 28/28, including the snapshot comparison.
- `npm run api:check`, `npm run lint`, `npm run format:check`, and
  `npm run typecheck`: passed.
- `npm test`: 157/157 passed. `npm run test:server`: 5/5 passed.
  `npm run build`: passed.
- `node --test scripts/api-conventions.test.mjs`: 36/36 passed.
- `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/m3-02-api-conventions.md`:
  passed against preview `cf30ad8dbf26c56dbfa3315411032a28a6826b6e`.
  The report retains 55 pre-existing success-metadata gaps; they are not claimed
  as fixed by this task.

Logs and retained TRX results are under local `artifacts/`. No live-browser,
deployed-environment, or manual acceptance run was performed.

## Engineer-run manual acceptance

Use an isolated development database initialized through the documented
[migrate/seed workflow](../architecture/migrations-and-seed.md). Do not reset a
current database merely to see new sample records. Existing seeded databases
are intentionally unchanged by repeat seeding.

1. Sign in as the seeded manager `mihai`. In Properties, select Aurora 4B
   under **Ownership, lease and occupancy history**. Expect two open-ended
   owners and one historical ended record, each with its own start/end.
   The dates are relative to the configured demo reference month.
2. In Residents & leases, use **Record unit ownership** to select another
   existing person and the same unit. Supply a start date; leave the end blank.
   Save, reload the unit history, and verify both owners remain.
3. Edit one owner's dates. Set an end later than its start, save, and reload.
   Clear the end and save again; expect Open-ended. Submit stale record versions
   through the API and expect 409, not an overwrite.
4. Try equal/reversed dates and a missing start through the API. Expect safe
   422/400 ProblemDetails with correlation IDs and no successful audit entry.
5. Record ownership for a shared storage unit. Select that unit in history:
   expect ownership records without a shared-unit lease/occupancy request.
6. With a resident account and building role, verify only that person's
   ownerships are returned, never a co-owner's personal record. A current
   owner without a lease must see the owned unit in maintenance-unit choices;
   an ended/future ownership must not independently authorize current access.

## Seed examples and preservation

Fresh demo seed: Aurora 4B has two current owners (one is `ana`) and an older,
ended record; 4C has an additional future dated owner. All 60 units retain their
original owner. New sample IDs are reserved separately, preserving existing
fixture IDs, random values, billing data, and credentials. Total: 63 ownership
records. The seed marker remains repeat-safe and never inserts these samples
into an already seeded database.

## Scope and evidence boundaries

Ownership share is optional and omitted. No migration is needed because the
existing table already contains both foreign keys, inclusive From, optional
exclusive Until, rowversion, and the date-order SQL check. Broader person
provisioning, occupancy-history reporting, and the full lease state machine
remain separate requirements. Automated results and any actual browser
verification must be recorded with the task milestone; the cases above are not
a claim that unperformed manual steps passed.

## Integration and deployment update (2026-12-14)

The saved branch now integrates preview
`0694ed2efeef912a2f62ef2511043dae8092b17c`, including the already-merged M2-01
property inventory work from PR #330. Main was rechecked at
`aab77de6d2835ee912275f60838b47f1be38e484`. The only preview merge conflict was
ADR 002; both the ownership and property-inventory updates were retained.

Fresh pre-PR checks against that integrated application code:

- `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~Ownership|FullyQualifiedName~PropertyInventory|FullyQualifiedName~MigrationSeedTests|FullyQualifiedName~ApiContractTests'`:
  passed 51/51 SQL-backed tests using a disposable database.
- From `frontend`: `npm run api:check`, `npm run lint`,
  `npm run format:check`, `npm run typecheck`, and `npm run build`: passed.
  `npm test`: passed 164/164; `npm run test:server`: passed 5/5.
  These commands used the existing cached Linux dependencies, not a new install.
- `node --test scripts/api-conventions.test.mjs`: passed 36/36.
- `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/m3-02-pr-api-conventions.md`:
  passed; 49 existing success-metadata gaps remain explicitly unresolved.
- `.\scripts\Test-MigrationPolicy.ps1 -BaseRef origin/preview`: passed;
  13 versioned migrations, with integrated history unchanged.

At the engineer's request, the integrated application was rebuilt and deployed
locally with
`.\scripts\Deploy-Rancher.ps1 -ProjectName clteam-building-operations`.
The website at `http://localhost:8090` serves the ownership UI; frontend,
backend, and SQL containers are healthy. Independent requests to
`/health/ready`, `/sign-in`, and `/config.json` returned 200, and served
JavaScript contains the new multi-owner history explanation.

The existing SQL volume and login configuration were retained. Deployment did
not bootstrap, reseed, or reset the database: before/after counts remained
60 ownerships, 68 units, and 5 local login records. Consequently, the fresh-only
63-record ownership fixture above is not a prerequisite for checking this
retained database; create a second owner through the manager form instead.

The engineer subsequently authorized a commit and PR into preview. This update
does not claim authenticated browser acceptance, screenshots, full-backend-suite
execution on the latest tree, issue closure, or a Done transition. The manual
acceptance steps above remain pending engineer review.
