# PX-03: consistent client and server validation

- Work item: [PX-03 #197](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/197).
- Status: implemented and locally verified; implementation publication and human review pending.
- Authorship: Copilot-assisted specification. Ryan approved the scope below
  and explicitly authorized committing this specification before code changes
  on 2026-12-30. This does not establish personal AI-03 authorship or AI-04 credit.
- Checked Preview: `454a11ec0ac89a5f8c3601b044800e8dae848a24`.
- Compared Main: `ff238f44d617d909114a0ce756c59c028f24e952`.
- The existing PX-03 branch starts clean at that Preview revision.

## Problem and agreed scope

The requirement is: "Validate on both the client and the server, with
consistent field-level messages." FE-C05 #91 already supplies React Actions,
pending/duplicate-submit protection, retained values, server field errors and
first-invalid focus. BE-C05 #101 already supplies safe centralized errors.
Extend these mechanisms rather than replace them.

Ryan approved applying a shared request-validation policy across API-backed
forms, retaining server-only authorization, state and domain rules. Native
browser bubbles currently use different wording from MVC. The shared field
matcher also discards parent/index paths, so one nested error can mark other
fields with the same final name.

Open PX-01 PR #377 changes shared files and currently needs target integration.
Ryan approved proceeding independently from current Preview, avoiding pagination
changes and rechecking integration later. Do not merge that unapproved feature,
repair its conflicts or change its collection behavior as part of PX-03.
Recently merged M3-08 #378 adds a PDF form; preserve its upload authority,
file/content checks, pending state and safe error behavior.

## Client/server contract

- MVC remains the authoritative request validator. Keep routes, request
  shapes, validation limits, enum/binding semantics, authorization order and
  success payloads unchanged.
- Use one safe message policy for standard required, length, format and range
  validation. Export that policy as OpenAPI metadata and generate its frontend
  representation using existing tooling, without a new external dependency.
  Generation/check commands must detect stale output.
- Standard request-validation message wording intentionally becomes consistent;
  document that error-prose change in API conventions. Preserve correlated
  HTTP 400 ValidationProblemDetails, its errors dictionary and safe title.
  Do not expose rejected values, parser exceptions or stack traces.
- Preserve existing 409 conflicts, 422 domain errors and their codes/details.
  Authorization, concurrency, stored-state checks, file-content validation and
  financial/lifecycle rules remain server-authoritative. Existing client-only
  cross-field callbacks remain supplementary feedback, not permission checks.
- Shared API forms validate rendered, enabled controls before sending a write:
  required/whitespace, length, applicable format, number bounds/precision and
  declared date/pattern constraints. Produce inline errors and focus the first
  invalid control rather than competing native browser bubbles.
- Retain native constraint attributes as declarative limits and accessibility
  metadata. Audit relevant field aliases and format/limit omissions; do not
  silently invent tighter business limits or loosen existing server rules.
- Match normalized complete field paths, including array indexes and JSON-root
  prefixes. Exact paths take precedence; allow an unambiguous request prefix
  only when it cannot assign an error to another nested field. Unmapped errors
  stay visible in the form alert.
- Failed client or server validation preserves drafts, selected files and retry
  values. Editing clears obsolete feedback; valid submissions preserve pending,
  duplicate-submit, success and dialog-focus behavior.

## Architecture, persistence and security

Update Proposed ADR 006 and the rendering strategy for the shared validation
flow without accepting the ADR. Assess SEC-01: client validation improves
feedback but does not replace backend validation or create a trust boundary.
Generated policy metadata contains only public rule messages, never submitted
values. No browser storage, logging of drafts, new service, secret or destination.

Review the data model/dictionary; no persistence, query-access-path, schema,
index, ERD relationship, normalization/embedding, transaction or pooling change
is intended. No migration or performance claim is needed. Runtime/package
pins remain unchanged; document generation-command changes and actual checks.
Synchronize API conventions, OpenAPI/client artifacts and focused tests.
Keep existing ARC-08 legacy metadata gaps visible.

## Acceptance and verification

1. Shared forms reject representative invalid required, whitespace, length,
   format, range and precision inputs without a write; valid inputs still submit.
2. Representative direct API requests rejected by MVC use the same policy
   messages as the client. Include nested request arrays, contact formats and
   numeric bounds. Assert 400, safe problem title/errors and trace/header
   correlation; preserve representative 409/422 behavior.
3. Distinct nested fields and repeated names receive only their own errors.
   JSON-root/case/prefix normalization must not merge array indexes. Unmapped
   problems remain visible; first-error focus follows rendered form order.
4. Pending/duplicate guards, retained drafts/files, correction/retry, existing
   repair/billing callbacks, lease uploads and permission tests remain valid.
5. Add focused component/unit and real-SQL/API tests. Use synthetic real-browser
   evidence for client rejection, inline/focus feedback, server rejection,
   retained values, pending protection and successful correction. Synthetic
   browser checks do not establish hosted acceptance.
6. Run generated-client/policy freshness, ARC-08 tests/checker against refreshed
   Preview and inspect its coverage/gap report. Run applicable lint, formatting,
   typecheck, frontend/server tests, production build and isolated SQL tests.
   Record exact commands/results and runtime differences; do not infer execution
   from generated contracts or a passing documentation checker.

No implementation commit, push, pull request, issue closure, Done transition
or ADR acceptance is authorized by the specification-only commit approval.

## Implementation and verification (2026-12-30)

Ryan approved rebasing the specification and carrying the uncommitted changes
onto refreshed Preview after #377 merged. The checked target is now
`0b17c1641c956e8ab04df10142a1e73254a99885`; Main remains
`ff238f44d617d909114a0ce756c59c028f24e952`. The rebased specification-only
commit is `10485b51f27a12396f36ee2019e528f3f44aa3fe`. PX-01 paging, filtered
counts, complete map/choice reads and collection behavior are preserved.
Open #379 concerns lease-upload reconciliation; PX-03 does not change its
disclosure, attachment lifecycle or server authority.

The agent implemented and executed the checks below. Ryan approved scope,
the initial specification commit and the rebase; this record does not attribute
the implementation, test execution or defect detection to Ryan.

- MVC metadata supplies standard messages without changing annotation bounds.
  String-length validation retains separate minimum/maximum messages; array
  bounds use item wording. Email/phone attributes' built-in initialized defaults
  are normalized alongside other default annotations.
- OpenAPI exports the public policy; the existing generator produces both
  client types and messages. The regenerated client types retain the existing
  schemas because no operation/request/response shape changes.
- Shared controls validate before pending disables them. Exact complete
  paths/indexes, recognized root prefixes and explicit lease-term aliases
  prevent unrelated nested fields from sharing errors. Unmatched errors remain
  in the alert. Unnamed required confirmation checkboxes retain stable local
  field keys, so suppressing browser bubbles cannot bypass deletion consent.
- Existing pending/lease regression fixtures now supply required fields instead
  of relying on `fireEvent.submit` bypassing browser validity. Repair whitespace
  feedback uses the shared required message; its pending, draft and server-error
  focus assertions remain.

### Executed checks

| Command | Result |
|---|---|
| `.\scripts\Update-OpenApi.ps1` | Passed; build 0 warnings / 0 errors; refreshed policy metadata. |
| `npm run api:generate` / `npm run api:check` | Passed; both generated outputs checked. A temporary stale-policy mutation was rejected with `Generated validation messages are stale. Run npm run api:generate.` and the exact original bytes were restored before the successful freshness check. |
| `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~BuildingOperations.Tests.ApiTests'` | **426/426 passed** against disposable SQL, including PX-03 required/format/length/pattern/array/range/nested cases, PX-01 list queries and safe 400/409/422 regressions. |
| `npm run lint` / `npm run format:check` / `npm run typecheck` | Passed, including under the existing pinned Node build image. |
| `npm test -- --maxWorkers=1 --reporter=dot` | **347/347 passed**, including 19 focused shared-form cases and existing permission, pending, financial, lease and upload tests. |
| `npm run test:server` | **13/13 passed** on the pinned runtime. |
| `docker build --tag buildingops-px03-validation:10485b5 --file frontend\Dockerfile frontend` | Passed; existing Dockerfile ran `npm run build` successfully. No Dockerfile, image pin or dependency version changed. |
| `npm run test:e2e -- e2e/data-view-states.spec.ts --reporter=line` | **7/7 passed**, using `PX02_BASE_URL=http://localhost:8098` and `PX02_BROWSER_CHANNEL=msedge` against the local production image. |
| `node --test scripts/api-conventions.test.mjs` | **42/42 passed**. |
| `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md` | Passed against `0b17c16`; **140 operations, 33 retained success-schema gaps, 0 failures**. The report was inspected; it does not establish runtime execution or complete legacy coverage. |
| `git diff --check` | Passed. |

The final frontend suite ran inside the existing Alpine/musl build image:
Node **24.23.0**, bundled npm **11.21.3**, verified by executing both tools.
Initial host checks used Node 26.13.0/npm 11.20.0; the process-only
`NODE_OPTIONS=--no-experimental-webstorage` addressed that host's jsdom setup.
CI's Node 24.22.3 and offline helpers' npm 11.19.1 retain their documented
validation/cache roles. They were not changed or claimed identical to the image.
The new generation wrapper changes commands only and uses the already-declared
`openapi-typescript`; no new dependency or package-manager installation was added.
Docker performed the existing manifest's routine `npm ci`.

An intermediate pinned-runtime run failed an existing unit-detail timing
assertion with `expected ... to have a length of 3 but got 1`. An unchanged
Preview replay and a current-tree isolated replay each passed 9/9; the final
full run above passed without changing that test or unit-detail implementation.
React key/`act(...)` warnings remain visible; no unrelated warning cleanup or
test exclusion was made.

### Browser evidence and limits

The synthetic Chromium/Edge flow verified whitespace and email rejection
without a POST, inline descriptions and first-error focus, a correlated mocked
MVC rejection with retained values, correction/retry, pending controls and a
duplicate-submit guard, followed by success. Direct MVC behavior was verified
separately by the real-SQL tests; the browser fixture intercepts API calls and
does not establish an integrated UI/API/SQL or hosted run.

![Synthetic server field error with retained values](../images/px-03-inline-error.png)

![Synthetic corrected form after successful retry](../images/px-03-corrected.png)

The agent inspected both screenshots. Owned frontend containers, verification
image tags and the temporary baseline archive were removed after checks.
No implementation commit, push, PR, issue comment, task-hour mutation, closure,
Done transition or ADR acceptance was performed. Human review and authorization
for implementation publication remain necessary.

## Publication integration (2026-12-31)

Ryan committed the implementation as
`a2d3cf76e53dab7165eef54f38f76ff35ef4f015` and subsequently authorized a PR
into Preview. This supersedes the earlier publication-authorization status,
without changing the historical verification record above or rewriting his
commit. The refreshed Preview revision is
`01f6d71a5b117f862197ff38c86fb0bb167d9d28`; Main remains
`ff238f44d617d909114a0ce756c59c028f24e952`.

Preview's merged #379 PDF-picker reconciliation and #380 archived-unit lease
scheduling fixes were integrated. The first combined frontend run passed
350/352 tests: two newly merged PDF-size cases supplied their file only through
mocked FormData, so shared required validation correctly saw an empty picker.
The agent populated the simulated picker as well, preserving the PDF-specific
size checks rather than changing runtime validation or weakening assertions.

The agent executed these additional checks on the integrated tree:

| Command | Result |
|---|---|
| `npm run api:check` / `npm run lint` / `npm run format:check` / `npm run typecheck` | Passed. |
| `npm test -- --maxWorkers=1 --reporter=dot` | **352/352 passed**, including the merged PDF-picker tests and the corrected size-case fixtures. Existing React key/`act(...)` warnings remain. |
| `npm run test:server` | **13/13 passed**. |
| `npm run build` | Passed on the existing host Node 26.13.0/npm 11.20.0. The process-only webstorage flag was used for jsdom; no toolchain pins changed. |
| `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~Px03\|FullyQualifiedName~M306SchedulerEndsNaturallyExpiredLeaseAfterUnitArchival\|FullyQualifiedName~MalformedInputReturnsFieldErrors\|FullyQualifiedName~MeterReadingsDistinguishInvalidDates'` | **17/17 passed** against disposable SQL, including #380's scheduling regression and safe 400/409/422 behavior. |
| `node --test scripts/api-conventions.test.mjs` | **42/42 passed**. |
| `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md` | Passed against `01f6d71`; inspected report: **140 operations, 33 retained success-schema gaps, 0 failures**. |
| `git diff --check` / `git diff --cached --check` | Passed before publication. |

The 426-test backend run, pinned-image Docker build and seven synthetic browser
scenarios above were executed before this integration, against `0b17c16`.
They were not rerun in full on the new target and must not be presented as
new-target results. The refreshed component tests cover the upload interaction;
the browser evidence still uses mocked API responses and does not establish
hosted or integrated browser/API/SQL acceptance.

Ryan approved a **1.00-hour session-based estimate**, allocated once to #197.
Its previously unset native **Hours Logged** field was set to **1.00** and read
back successfully. The estimate rounds approximately 0.90 hours of recorded
agent/model/tool execution at the calculation cutoff, excluding permission and
answer waits (including the overnight pause) and the intervening idle period.
It does not measure Ryan's personal active effort or claim time saved.

This publication does not change SQL entities, relationships, indexes, query
access paths, transaction boundaries or embedding decisions; the reviewed data
model and dictionary therefore need no edits. API validation wording and public
policy metadata are documented in the same change; authorization, safe errors
and domain statuses remain unchanged. ADR006 remains Proposed. CI, human review
and any remaining hosted acceptance must be checked separately. Neither issue
closure nor a Done transition is authorized.

### Initial PR CI follow-up (2027-01-01)

PR #381 targets Preview. Its initial API job passed **603/603 tests**, then
rejected two whitespace locations in the new binary-version test's anonymous
initializer. The agent split those properties onto separate lines and ran the
existing formatter only on PX-03's changed C# files.
`.\scripts\Test-CSharpFormatting.ps1 -BaseRevision origin/preview` then passed.
The initial Windows check encountered checkout CRLF markers; the existing
formatter normalized the affected working copies without adding toolchain
changes. The code correction changes whitespace only.

Initial CI also passed Compose/image checks, migrations, documentation and
Windows local-credential checks. Its frontend dependency gate reported five
HIGH findings in existing unchanged `js-yaml` 4.3.2 and `ws` 8.23.0; the redacted
Git-history scan reported three findings without identifying their files.
These gates remain unresolved. No dependency adoption, suppression, secret
inspection or history rewrite was performed. The PR description records the
current evidence and limits; new-head CI is a separate verification.

### Month-boundary CI fixture correction (2027-01-01; local evidence)

Run `53165847535`, at PR head `66fe062`, failed API validation with
`future_reading` instead of the asserted `invalid_reading_period` and failed
the fresh M5 browser fixture with a reading POST returning `409` instead of
`201`. On the first day of a month, the former test's out-of-period reading
was tomorrow; the latter scenario issued through the current month's first
day before trying to record yesterday's reading. Both API responses correctly
enforced the existing domain rules.

The agent corrected the reading-period test to anchor its closing boundary
in the previous month. The dedicated fresh CI fixture now sets
`DEMO_REFERENCE_DATE` to UTC today minus two days, after its exact disposable
project guard. The browser derives its monthly billing boundaries from that
same explicit canonical ISO reference; newly recorded readings still use
actual today/yesterday. The seed's unissued monthly closing boundary is thus
strictly before yesterday, including January 1/2 and leap/year boundaries.
Missing or invalid references fail explicitly. The ordinary signature fixtures
retain their existing reference. Runtime validation, monthly exact-boundary
readings and issued-period protection are unchanged.

Checked targets remain Preview `01f6d71a5b117f862197ff38c86fb0bb167d9d28` and
Main `ff238f44d617d909114a0ce756c59c028f24e952`. This correction reuses the
existing seed, disposable-project guard, browser workflow and isolated SQL
runner. It preserves #379's upload interaction and #380's archived-unit
scheduling implementation; no unrelated feature work is included.

| Local check | Actual result |
|---|---|
| `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~ReadingPeriods\|FullyQualifiedName~MeterReadingsDistinguishInvalidDates\|FullyQualifiedName~Px03'` | **18/18 passed** against isolated SQL, including bounds, overlaps/concurrency, legacy periods and safe 400/409/422 policy. |
| `npm run format:check` / `npm run typecheck` from `frontend` | Passed after formatting the changed browser fixture with existing Prettier. |
| `dotnet format whitespace backend.Tests\backend.Tests.csproj --include backend.Tests\ReadingPeriodTests.cs --verify-no-changes --no-restore` | Passed after the existing formatter normalized that file's Windows line endings; workspace-loading warnings remained. |
| `.\scripts\Test-SignatureScenarios.Tests.ps1` | Passed scenario isolation, failure propagation, evidence retention and disposable-project guards. |
| `docker build --tag buildingops-px03-ci-fix-frontend:66fe062 --file frontend\Dockerfile frontend` / `docker build --tag buildingops-px03-ci-fix-backend:66fe062 --file backend\Dockerfile backend` | Passed using unchanged pinned Dockerfiles and separate verification tags, without replacing existing application tags. |
| `npm --prefix frontend run test:e2e -- billing-prerequisites.spec.ts --output ../artifacts/playwright/px03-date-verification` | **1/1 passed** against those current production images and a uniquely named fresh synthetic SQL fixture with the shifted reference. Browser request-failure diagnostics were emitted; the scenario's UI/API/persistence assertions passed. Owned containers, volumes and image tags were cleaned afterward. |
| UTC fixture-invariant check, every date in 2024–2031 | **2,922 dates passed**, including first/second days, leap days and year boundaries: issued boundary precedes yesterday, and the invalid-period reading is never future. |
| `node --test scripts/api-conventions.test.mjs` / `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md` | **42/42 passed**; inspected report retains **140 operations, 33 existing success-schema gaps, 0 failures** at the checked Preview revision. |

These are local, uncommitted corrections, not new-head CI results. The complete
603-test suite and every browser scenario were not rerun. The remaining npm
audit findings in unchanged `js-yaml`/`ws` and historical Gitleaks findings for
the synthetic CSRF marker remain unresolved; no dependency changes, scanner
exceptions or history rewrite were applied without explicit human approval.
No additional task hours, issue closure or Done transition is claimed.

ARC-08 is unaffected: the changes alter test dates/fixture configuration only,
not routes, parameters, responses, errors, headers or date formats. OpenAPI and
generated client artifacts therefore remain unchanged. The reviewed data model,
dictionary and index access patterns remain valid because no schema, query,
transaction or persistence change is involved. SEC-01 trust/authorization/data
boundaries, deployment architecture and runtime/toolchain pins are unchanged;
no ADR decision changes, and ADR006 remains Proposed.

### Authorized existing-dependency patches (2027-01-01)

Ryan explicitly authorized `ws@8.23.4` and `js-yaml@4.3.3` overrides, the
exact synthetic CSRF marker/file scanner exception, validation, publication to
existing PR #381, description maintenance and CI verification. The dependency
manifest edit and locked install succeeded; the execution permission system
still denied the scanner exception. No alternative suppression, default-rule
change or history rewrite was attempted. The authorized package changes
appeared in published commit `c141c0bd515d1605da56d81e2d82fcb531d69240`; authorship
or publication of that concurrent commit is not attributed to the agent.

Both packages were already transitive and remain nondirect. Comparing the
lockfile with `bb45cd2` verified exactly the two authorized existing records
changed. See the [exact-version vetting and approval record](../dependency-vetting.md#px-03-existing-npm-security-overrides-2027-01-01).
The frontend guide distinguishes these security overrides from older
feed-availability selections. Existing host Node 26.13.0/npm 11.20.0, pinned
Docker Node 24.23.0/npm 11.21.3, CI Node 24.22.3 and offline npm 11.19.1 retain
their separate documented roles; no runtime, build-command or toolchain pin
changes.

| Check at source commit `c141c0b` | Actual result |
| --- | --- |
| `npm install --package-lock-only --ignore-scripts --no-audit` / `npm ci --no-audit` from `frontend` | Passed through the configured feed. |
| `npm run lint` / `npm run format:check` / `npm run api:check` / `npm run typecheck` from `frontend` | Passed. |
| `npm test -- --maxWorkers=1 --reporter=dot` / `npm run test:server` / `npm run build` from `frontend` | **352/352**, **13/13** and production build passed. Existing React key/`act(...)` warnings remain. Host validation used process-only `NODE_OPTIONS=--no-experimental-webstorage`. |
| `npm audit --audit-level=high` from `frontend` | Exited 0: **two Moderate findings, no High/Critical findings**. Moderate risks are not declared fixed or accepted. |
| `node --test scripts/api-conventions.test.mjs` / `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md` | **42/42 passed**; inspected report retains **140 operations, 33 success-schema gaps, 0 failures** against Preview `01f6d71`. |
| [Hosted frontend build/test/Trivy audit](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/53190270543/job/164713788533) | Passed at `c141c0b`, resolving the five previously reported High findings. |

At that hosted readback, documentation, Windows credentials and migrations
also passed; API and Compose were still running and secret scanning failed.
Later-head CI must be checked separately; no all-green PR claim is made.
The denied scanner change, backlog refresh and threat-model maintenance update
were not bypassed. No new task-hour allocation, issue closure or Done transition
is claimed.

This dependency-only follow-up changes no API route, schema, error, header,
retry/date/money contract or domain rule; OpenAPI/client artifacts stay fresh
and unchanged. SQL model, dictionary, ERDs, indexes/access paths, normalization,
transaction/pooling and service boundaries remain valid without no-op edits.
SEC-01's E2 controls remain in force; its supplemental maintenance evidence edit
was denied, not applied. Stable threat IDs, trust boundaries and ADR decisions
are unchanged. ADR006 remains Proposed.

### Exact synthetic-fixture scanner correction (2027-01-01)

At source `9e457ad351809716ab18cd242358b30905517e42`, PR #381 has six
successful checks and the Git-history secret check alone failing in
[run 53195931067](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/53195931067).
The renewed remediation request permitted the previously authorized
[Gitleaks configuration](../../.gitleaks.toml). Earlier execution-policy
denials above remain historical facts, not the current configuration state.
No full secret-scan log retrieval or alternative authentication was used.

The configuration extends all default rules and adds a `generic-api-key`
allowlist requiring both the exact `px03-synthetic-csrf` noncredential marker
and the exact `frontend/e2e/data-view-states.spec.ts` path. The browser's
intercepted response and real runtime antiforgery controls remain unchanged.
The [scan policy](../operations/security-scanning.md#px-03-git-history-false-positive-scope-2027-01-01)
records Ryan's explicit approval and scope maintenance; SEC-01's I3/E2
maintenance note records verified controls and remaining ownership.

The agent ran disposable synthetic controls with CI's unchanged pinned image,
`ghcr.io/gitleaks/gitleaks:v8.30.1@sha256:c00b6bd0aeb3071cbcb79009cb16a60dd9e0a7c60e2be9ab65d25e6bc8abbb7f`:

| Local scanner command | Actual result |
| --- | --- |
| `gitleaks dir --redact --no-banner --log-level fatal --report-format json --report-path <report>` on synthetic controls with defaults | Exited 1; all three controls detected. |
| Same command with `--config <repository .gitleaks.toml>` | Exited 1; exactly two controls retained: a different marker in the approved file and the approved marker in a different file. The exact approved pair is excluded. |
| `gitleaks git --log-opts="--full-history -m HEAD" --redact --no-banner --log-level fatal --report-format json --report-path <report> --config <repository .gitleaks.toml>` on source `9e457ad` | Exited 0; zero findings. This is local full-history evidence, not CI on the published correction. |

The initial alternate synthetic control was not detected by defaults, so it
could not establish exception coverage. The agent replaced it with a marker
that defaults demonstrably detect before rerunning both policies; the final
three/two control counts above are the verified results.

Checked targets remain Preview `01f6d71a5b117f862197ff38c86fb0bb167d9d28`
and Main `ff238f44d617d909114a0ce756c59c028f24e952`. The board still lists
#197 as Todo, assigned to the contributor; no status, hours or issue closure
change is made. Applicable PX-03 validation behavior, PX-01 reads, PX-02
view states and existing upload/billing regressions remain preserved.

ARC-08 is unaffected by this scanner-only correction: no runtime route,
parameter, response, error, header or date/money contract changes. No OpenAPI
or generated-client change is needed. The reviewed data model/dictionary,
ERDs, indexes/access paths, normalization and transaction/pooling boundaries
are unchanged. No service or deployment boundary, dependency/toolchain pin or
ADR decision changes; ADR006 remains Proposed. SEC-01 and the scan policy
are maintained in this same change. Human review and published-head CI are
still required; local scanner success does not establish AI-04 completion.
