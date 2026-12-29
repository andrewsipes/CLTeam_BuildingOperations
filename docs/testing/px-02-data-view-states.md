# PX-02 data-view states

Requirement: [#196](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/196):
"Every data view must handle loading, empty, error, and success states."

## Baseline and continuity

The topic branch starts at Preview
`b33873209f82e19914c2c7ebc7f32286652de876`. Main was checked at
`ff238f44d617d909114a0ce756c59c028f24e952`. During verification Preview moved
to `45756c85b6ac09f871b6c44616986e750c01c9e4`; its intervening backend-image
and deployment-document changes do not alter the affected frontend or tests.
Main did not move. This change does not merge either target.

The board lists PX-02 Todo, FE-C04 (#90) and FE-C05 (#91) Done. Their criteria
still apply. Reuse the merged FE-C04 work in #318/#326, shared `Collection`
and `useLoad`, the typed client, workspace cache, and existing form validation.
No overlapping open frontend PR was found during the check. Other PX items,
including server-side list queries and date/money presentation, remain separate.

## Existing view coverage

This is a code/test inventory, not a new browser walkthrough of every dataset.
Read with the [rendering-strategy audit](../architecture/frontend-rendering-strategy.md#fe-c04-existing-view-audit).
Valid zero counters and optional missing values are successful results, not
transport failures. Scope selection, 403 and 404 remain distinct from empty.

| View family | Existing state implementation | Regression evidence |
|---|---|---|
| Configuration, session, building and lease bootstrap | Connecting/loading; errors and retry; no assignments or scope selection; authenticated workspace/lease | `App.test.tsx`, `auth.test.ts`, routing tests |
| Dashboard role summaries, work queues, maps, announcements, notifications, profile and saved layout | Independent loading/errors; valid zero/empty children; populated modules; refresh or layout reload | `dashboard.test.tsx` |
| Properties and floor maps | Scoped geometry loading/error/retry; empty floors/units; map/inventory; separate layout lookup feedback | `properties.test.tsx`, `permissions.test.tsx`, floor-map/layout tests |
| Unit details and optional domain sections | Loading, 403/404/error/retry; absent current lease; empty or populated independent paginated sections | `unit-detail.test.tsx` |
| Work-order queue, reporting choices, detail, staff notes, comments and attachments | Collection states; independent choice statuses; detail loading/error/retry; explicit empty child records | `permissions.test.tsx`, `workflows.test.tsx` |
| Residents, people, households, leases, ownership and occupancy | Shared collection states; independently identified choice states; selected-unit histories; new-household continuity | `permissions.test.tsx`, `ownership.test.tsx` |
| Billing collections, utility choices, settings, statement details and reading dialogs | Loading/error/retry; empty and filter-empty records; populated tables/details; explicit absent statement children | `billing-navigation.test.tsx`, `permissions.test.tsx`, `workflows.test.tsx` |
| Announcements and inbox | Shared collection states; announcement-floor status/error/empty choices | `ui.test.tsx`, `workflows.test.tsx`, permissions tests |
| Administration directory, selected contacts and assigned roles | Independent lookup/detail loading/errors and empty results; populated scoped records | `permissions.test.tsx` |
| Audit and Settings | Collection states; independent filter/catalog/policy feedback; resource-specific retry | `audit.test.tsx`, `permissions.test.tsx` |
| Availability and removed-unit discovery | Loading/error/retry; confirmed availability or empty/populated archived choices | Properties and floor-layout tests |

Test file paths above are under `frontend/src`. Source coverage is inherited
where no behavior changed; green tests do not prove hosted or full-browser coverage.

## Changed behavior and tests

Person, resident, household and occupancy-lease options distinguish pending
and failed reads from both empty and populated results. One refresh control
recovers failed lookups without performing a mutation. Independent successful
datasets remain visible. Floor creation/edit choices have the same distinction,
and the layout section explicitly announces its own pending/failure state.
The existing `UnitOptions` and successful form payloads are preserved.

Five focused component cases exercise loading, 503 failure, recovery to empty
and populated results, including independently completed lookups. The existing
pending/empty resident test now requires the explicit pending prompts.

[Browser tests](../../frontend/e2e/data-view-states.spec.ts) exercise six scenarios:
the four resident/lease lookup datasets, floor creation/edit choices, and the
inbox's shared collection. Each checks all four states, rejects a false empty
message after failure, and retries without a write. Browser requests and session
identity are synthetic; these tests do not verify SQL or backend authorization.
Screenshots for all four states are saved per scenario under
`artifacts/playwright`. They are local evidence, not uploaded PR images.

## Reproduce

Use the project's documented Node/npm setup and existing dependencies. In one
terminal from `frontend`, build and run a temporary production frontend:

```powershell
npm run build
$env:AUTH_MODE = 'Local'
npm run start -- --port 8095 --hostname 127.0.0.1
```

In another terminal from `frontend`:

```powershell
$env:PX02_BASE_URL = 'http://localhost:8095'
# Use installed Edge on Windows; omit this when using installed Chromium.
$env:PX02_BROWSER_CHANNEL = 'msedge'
npm run test:e2e -- data-view-states
```

No password, database bootstrap, seed, dependency installation or persistent
browser storage is needed. Stop only the temporary server you started.

The signature-scenario runner supplies `SIGNATURE_BASE_URL` from its explicit
`-BaseUrl` argument. These tests accept that setting when `PX02_BASE_URL` is
unset; an explicit `PX02_BASE_URL` takes precedence for standalone runs.
Both paths require HTTP localhost and fail explicitly when no URL is supplied.
For a CI-equivalent targeted run, unset `PX02_BASE_URL`, set
`SIGNATURE_BASE_URL` to the temporary frontend, then run the same six tests.
The responses remain synthetic even when the runner uses a Compose frontend.

## Validation and limitations

### CI origin correction (2026-12-28)

The required [Compose job](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/51864424455/job/160346721037)
failed in `Seed PX-08 data and run isolated browser scenarios`, before any
PX-02 state assertions ran. All six PX-02 tests reported
`Error: Set PX02_BASE_URL to a local frontend.` The existing runner supplies
`SIGNATURE_BASE_URL`; the new spec previously ignored that input. The spec
now accepts the runner's URL while preserving the explicit PX-02 override
and the HTTP-localhost restriction. No CI scenario, assertion or image gate
is removed or skipped.

Preview was refreshed at `45756c85b6ac09f871b6c44616986e750c01c9e4`
and Main at `ff238f44d617d909114a0ce756c59c028f24e952`. Both runners
use `SIGNATURE_BASE_URL`. PX-02 remains open/In progress; FE-C04/FE-C05
remain Done with their criteria preserved. The project board now lists #373
in PX-02's Linked pull requests field. No overlapping open frontend work was
found.

Local verification used the existing Node 26.13.0/npm 11.20.0 installation
and Edge, with a freshly built temporary production frontend:

- `npm run lint`, `npm run format:check`, `npm run typecheck`,
  `npm run build`: each passed.
- With `PX02_BASE_URL` unset and
  `SIGNATURE_BASE_URL=http://localhost:8095`,
  `npm run test:e2e -- data-view-states`: six passed.
- With `PX02_BASE_URL=http://localhost:8095` and
  `SIGNATURE_BASE_URL=https://example.invalid`,
  `npm run test:e2e -- data-view-states --output ../artifacts/playwright/px02-explicit-origin`:
  six passed, verifying the standalone override takes precedence.
- `npm run test:e2e -- data-view-states --grep people.choices --output ../artifacts/playwright/px02-origin-guards`:
  three intentionally failing invocations verified explicit rejection before
  navigation: non-local shared URL, neither URL configured, and non-local
  PX-02 override despite a valid shared URL. Each exited unsuccessfully with
  the expected configuration/localhost error; these are negative checks,
  not successful application scenarios.
- Root `.\scripts\Test-SignatureScenarios.Tests.ps1`: passed isolation,
  failure propagation, evidence retention and disposable-project guards.
- Root `node --test scripts/api-conventions.test.mjs`: 42 passed.
- Root `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md`:
  passed; inspected all 135 operations, 35 existing/unresolved success-schema
  gaps and zero failures.

The temporary frontend returned HTTP 200 and was stopped after testing.
Only browser-test URL selection and this runbook change; application code,
API contracts, SQL access paths, authorization, dependencies, toolchain pins
and deployment architecture are unchanged. Existing ADR/model/dictionary and
threat-model assessments remain valid. Full SQL/component suites and the
complete Compose/image job were not rerun locally for this test-only fix;
a fresh required-check result on the pushed revision remains necessary.

### PR preparation follow-up (2026-12-25)

The implementation was committed by the contributor as `4da3c8f` before PR
preparation; the earlier session's uncommitted status is historical. The agent
preserved that commit and reran the 102 focused component tests successfully.
Preview remained `45756c85` and Main remained `ff238f44` at the publication check.
Eight representative synthetic screenshots are included for review:
resident choices [loading](../images/px-02-residents-loading.png),
[error](../images/px-02-residents-error.png),
[empty](../images/px-02-residents-empty.png),
[populated](../images/px-02-residents-populated.png); floor choices
[loading](../images/px-02-floors-loading.png),
[error](../images/px-02-floors-error.png),
[empty](../images/px-02-floors-empty.png),
[populated](../images/px-02-floors-populated.png).
The original browser results below remain local execution evidence, not CI.

- `npm test -- src/permissions.test.tsx src/ui.test.tsx src/properties.test.tsx`:
  102 passed on the final component changes.
- Full `npm test`: initially 281 passed and 41 dashboard setup failures under
  Node 26.13.0 because `window.localStorage` was unavailable. With
  `$env:NODE_OPTIONS='--no-experimental-webstorage'`, all 322 passed.
  The final floor-create prompt received the subsequent targeted rerun above.
  No unrelated dashboard tests or toolchain pins were changed.
- `npm run test:server`: 13 passed.
- `$env:PX02_BASE_URL='http://localhost:8095'; $env:PX02_BROWSER_CHANNEL='msedge'; npm run test:e2e -- data-view-states`:
  six passed against the final production build (10.2 seconds). All 24 state
  screenshots were saved. The production frontend returned HTTP 200 before
  testing; the temporary server was stopped afterward. The same scenarios
  also passed against the development frontend.
- `npm run lint`, `npm run format:check`, `npm run typecheck`, `npm run build`:
  passed on the final frontend changes.
- `node --test scripts/api-conventions.test.mjs`: 42 passed.
- `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md`:
  passed against refreshed Preview `45756c85`; 135 operations, zero failures,
  35 existing/unresolved success-schema gaps. The report was inspected.
- `git diff --check`: passed.

Local validation used Node 26.13.0/npm 11.20.0, rather than the documented
Node 24.23.0 container/setup pin; this is an environment limitation, not an
approved toolchain upgrade or evidence of pinned-container CI. API routes,
payloads, statuses, retry transport, headers and generated artifacts are
unchanged. No SQL, identity, data flow, personal-data scope, storage, deployment
or dependency changes require an ADR/model/dictionary/threat-model amendment.

Hosted verification, CI on the submitted branch, human review, effort allocation,
and integration into Preview remain outstanding. Do not close #196 or mark its
board item Done until evidence is reviewed and closure is explicitly approved.
