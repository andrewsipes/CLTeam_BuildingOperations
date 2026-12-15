# M2-02 derived unit status validation

Part of [M2-02 #17](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/17).
Local branch: `m2-02-derived-unit-status`, based on Preview
`10717ae57089e59280012ea31f0b972081685723`. Main checked at
`d6d2cd42d320769a2423d2a514f62be58f082e39`; both unchanged on the initial M2-02
verification's final fetch. Subsequent Preview integration and combined
verification are recorded in
[the manager-controls validation](m4-02-manager-repair-controls.md).
Initial results below were executed on 2026-12-15 using isolated SQL Server 2022,
.NET SDK 10.0.405 and Node 24.22.3. Those runs did not change the shared stack.
The subsequently requested normal local deployment is recorded separately below;
no Azure deployment was performed.

## What is verified

| Requirement / edge | Evidence |
|---|---|
| Actual occupancy, independently from lease/access | Eight SQL date/lease/occupancy cases; draft activation regression verifies access before occupancy and Occupied only after recording move-in. |
| Every repair state and priority | All eight WorkStatus values, simultaneous active work, set/clear Unavailable, terminal fallback and reopen. |
| Manual marker, bounded required reason | SQL/API null/blank/whitespace/500/501 cases, missing state/version and malformed version. No manual derived-state setter. |
| Concurrency | Parallel same-revision requests produce one success/one conflict; stale and unchanged replays cannot overwrite the winner. |
| Role/resource privacy | Manager writes, administrator read-only, resident/technician denial, wrong-building IDs, staff-only occupancy, common-area null, private reason excluded from map/unit list/shared geometry/audit. |
| Warm cache | Work status and assignment changes are reflected in subsequent caller-scoped map reads without cached status or leaked occupancy/reason. |
| Upgrade integrity | Existing unit ID, number, area and rowversion retained; reason null; blank/overlength SQL writes rejected; no pending EF model changes. Existing fresh-seed/idempotence/upgrade tests pass. |
| Frontend | Severity labels/colors, independent occupancy, missing status not assumed healthy, required/trimmed reason, conflict draft retained, explicit reload/current revision, failed read retry, pending save blocks duplicate/discard actions, and no administrator-only editor. |

## Executed commands

Run backend commands from the repository root, frontend commands from `frontend`.
Cached dependencies were reused; no package was added or installed.

| Command | Result |
|---|---|
| `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~UnitStatus\|FullyQualifiedName~UnitAvailability\|FullyQualifiedName~LeaseDraftsDoNot'` | PASS, 21 tests. The last selector matches no test; draft activation is covered by the next run. |
| `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~Property\|FullyQualifiedName~Lease\|FullyQualifiedName~Occupanc\|FullyQualifiedName~Map\|FullyQualifiedName~Cache\|FullyQualifiedName~MigrationSeedTests\|FullyQualifiedName~LifecycleTests'` | PASS, 107 tests; overlapping coverage is not counted as additional unique tests. |
| `npm test -- src/properties.test.tsx src/permissions.test.tsx src/dashboard.test.tsx src/ownership.test.tsx src/App.test.tsx src/workspace-cache.test.ts` | PASS, 158 tests across six affected files, including the real workspace-cache wrapper and pending-save regression. |
| `npm run lint` | PASS, zero warnings. |
| `npm run format:check` | PASS. |
| `npm run typecheck` | PASS. |
| `npm run api:check` | PASS, generated client matches OpenAPI. |
| `npm run test:server` | PASS, 8 tests. |
| `npm run build` | PASS, production Next.js build. |
| `node --test scripts/api-conventions.test.mjs` | PASS, 39 tests. |
| `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md` | PASS, zero check failures, 115 operations. All 46 pre-existing success-metadata gaps remain reported; they are not claimed fixed. |
| `.\scripts\Test-MigrationPolicy.ps1` | PASS, 17 policy-counted versioned migrations, unchanged integrated history. The legacy `ImmutableHistory.cs` is excluded by that script. |

TRX evidence:

- `artifacts\tests\_f2b68ff054e6_2026-12-15_19_25_34_net10.0.trx`
- `artifacts\tests\_0ab3920aa1d8_2026-12-15_19_29_46_net10.0.trx`

The backend build used for OpenAPI also passed with zero warnings/errors.
Runtime warning messages about ephemeral Data Protection keys belong to the
disposable test containers, not a hosted-key verification claim.

## Bugs caught during validation

The first SQL run exposed two incorrect test fixtures: a technician role alone
does not grant building access without a work assignment. The fixtures were
corrected; existing authorization was not loosened.

The first combined UI run exposed two legacy map fixtures missing the new
`unitStatuses` contract. They were updated, and the complete affected test set
above was rerun successfully.

The production browser run found a real conflict-recovery bug that direct
transport mocks missed: the 30-second workspace cache returned the old private
availability revision after another session saved. Availability GET now bypasses
that cache, and the conflict test uses the real cache wrapper. Geometry and other
workspace reads retain their existing cache behavior.

The screenshot review also found that the existing map CSS overrode SVG font-size
attributes, making the new maintenance label spill into adjacent tiles. A scoped
status-label rule corrects the font size; the browser test measures the rendered
label against each seeded tile's actual SVG width.

## Browser and acceptance boundary

`frontend\e2e\unit-status.spec.ts` uses synthetic PX-08 data through the real
production frontend, API and SQL. It checks persistence after reload,
two-browser stale-edit protection, fallback after clearing, and resident/admin
privacy.

**PASS: one end-to-end scenario, 18.7 seconds**, on the final production build,
using installed Microsoft Edge (Chromium, headless). The final run also verifies
that every operational label fits inside its seeded SVG tile. The manager view
shows occupied unit 4B as Unavailable without changing its occupancy.

Executed session harness:
`& '<session-files>\m202-browser-validation.ps1'`.
Its Playwright CLI invocation used
`test --config <session-files>\m202-playwright.config.cjs --reporter line`,
one worker, no retries, and the installed Edge executable instead of downloading
a browser. The config selects only `unit-status.spec.ts`. Both harness and config
are session artifacts, not application code.

The harness used a unique disposable Compose project, fresh SQL/key volumes,
loopback-only random port and synthetic PX-08 credentials held in process memory.
It applied all migrations, seeded fixtures, verified HTTP readiness, ran the test,
then removed its containers, network and volumes. Shared application services
were not changed.

Screenshot retained locally:
`artifacts\m202-browser\unit-status-M2-02-availabi-3fbcb-e-it-and-role-privacy-holds\manager-unavailable.png`.
The final integrated browser run's synthetic screenshot is retained for PR
review at [manager unit availability](evidence/m2-02/manager-unavailable.png).

Map keyboard interaction, complete unit detail, polling/focus refresh,
zoom/print and deployment acceptance remain their separate M2 work items.
The isolated results do not imply a commit, PR, Preview merge, deployment, issue
closure or human acceptance.

## Requested normal local deployment

On 2026-12-15, the user explicitly requested redeployment for manual testing.
`.\scripts\Deploy-Rancher.ps1 -RequireLocalSecrets` passed from this branch,
without `-Bootstrap`, `-EnsureLocalAdmin`, `-Seed` or `-PublishedImages`.
Existing encrypted credentials were reused; an ignored `.env` was copied from
the template. The existing demo reference date was retained for this deployment.
Previous frontend/backend images were retained as `before-m202-local` tags.

Verified at **20:30 UTC**:

| Deployment check | Result |
|---|---|
| Website | `http://localhost:8090`; `/health/ready` returns HTTP 200. |
| Containers | Frontend, backend and SQL healthy; migration container exited successfully. Frontend/backend Compose labels point to this worktree. SQL stayed running. |
| Existing storage | `clteam-building-operations_operations-sql` and `clteam-building-operations_operations-keys` reused at their original mount paths. |
| Retained inventory | 68 units and 124 contacts before and after deployment. No seeding, account bootstrap or password reset. |
| Pending migrations | `20261215144844_LeaseDrafts` and `20261215191500_UnitAvailability` applied. All existing units initially have a null unavailability reason. |
| Manager browser/API | Existing demo login succeeds in native headless Edge. Aurora map returns 34 unit statuses; unit 4B is `Occupied` / `OpenIssue`. Private availability GET returns its concurrency version. |
| Manager UI | Properties -> Edit floors and unit layouts -> Unit to edit -> 4B displays the visible Set unit availability form. |
| Resident browser/API | Existing resident login succeeds. Occupancy is redacted and private availability GET returns HTTP 403. |
| Smoke-test scope | Read-only domain checks; no unit, lease, occupancy or repair records changed. Test sessions signed out; temporary browser profile removed. |

Executed session smoke helper:
`node <session-files>\m202-local-smoke.cjs`, with the existing encrypted demo
credential supplied only in process memory. No package installation was needed.
PowerShell's HTTP client did not retain the Secure localhost session cookie, so
authenticated verification used Edge rather than changing cookie security.

The app remains running for the user's manual acceptance testing. This is a
local deployment only, not a Preview/Azure deployment, commit, PR, issue closure
or claim of human acceptance.
