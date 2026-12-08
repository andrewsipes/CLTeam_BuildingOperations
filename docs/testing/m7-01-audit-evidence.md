# M7-01 / BE-C09 implementation evidence

Validation date: 2026-12-08. Part of
[M7-01](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/67) and
[BE-C09](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/105).

This report describes implementation and local verification on
`m7-01-audit-trail`. It is not evidence of deployment, a real Microsoft identity
provider sign-in, database-owner approval, or a merged change. Both issues remain
open pending review and explicit closure approval.

## Baseline and integration

The branch was created from refreshed preview
`8a268c44db35a8d805aa0e18f76d32fa58ee991c`. Main was also inspected at
`aab77de6d2835ee912275f60838b47f1be38e484`. Both were fetched again before PR
preparation and were unchanged; no overlapping open PRs were present.
The project board was unavailable because the current GitHub token lacks
`read:project`; the linked issues were read directly instead.

Existing code already provided semantic audit actions, request correlation,
append-only audit storage, authorization, a paginated viewer, and immutable
readings. It did not consistently capture entity type, before/after changes,
outcome, rejected attempts, Microsoft sign-in success, or unique scheduled-run
correlations. There was no reading-correction operation.

The pre-implementation [spec](../specs/m7-01-audit-records.md) was committed as
`a8c6427` before implementation. [ADR 007](../adr/007-structured-audit-records.md)
remains **Proposed**, not accepted. The
[architecture note](../architecture/audit-capture.md) documents capture,
transactions, privacy, and correction semantics separately from the viewer.

## Required record fields

| Requirement | Implementation | Executable evidence |
|---|---|---|
| Actor | Account ID plus Account/System/Anonymous/Unknown kind; no fictional account for rejected sign-ins | Required-event, sign-in and scheduler tests below |
| UTC timestamp | Capture normalizes timestamps to UTC; viewer renders ISO UTC | Required-event and scheduler tests assert zero offset; viewer test converts a non-UTC fixture |
| Entity type and ID | Tracked entity metadata and actual ID; rejected unallocated creation uses a uniquely identified OperationAttempt with intended entity context | Required-event and failed-operation tests |
| Action | Existing semantic domain action names retained | Required-event test asserts transition, billing, statement and payment actions |
| Before/after or structured changes | Central EF capture reads original/current allowlisted fields before accepting changes; sign-in/export/failure paths supply explicit structured context | Transition test asserts Submitted to Triaged; correction test verifies previous/effective values |
| Success/failure outcome | Successful record shares the domain transaction; failed attempt persists through an independent scope after the action unwinds | Rollback, scheduler rollback and post-commit failure tests |
| Correlation ID | HTTP trace matches the response header; each scheduled invocation gets a distinct ID | Required-event, local/Microsoft sign-in and scheduler tests |

Implementation entry points are
`backend/Shared/AuditCapture.cs`, `AuditFailures.cs`, `Changes.cs`,
`OperationsDbContext.cs`, `SessionAuthentication.cs`, and `ScheduledOperations.cs`.
`AuditEntry` stores the additive fields in `backend/Shared/Entities.cs`.

## Required event coverage

| Event family | Code path and rationale | Evidence |
|---|---|---|
| Sign-in events | SessionService records successful local and Microsoft sign-in with session creation; local endpoint and Microsoft callback hooks record safe rejections | Existing local-auth test extended; valid synthetic Microsoft code-flow test and nine invalid-provider cases extended |
| Role changes | Identity role endpoints retain semantic events; central capture adds role side effects inside an audited invitation transaction | Required-event test; existing role/invitation regressions remain in the full SQL suite |
| Leases | Existing create/update/cancel actions gain tracked changes and rejected-attempt capture | Required-event, unchanged-submission and failed-operation tests |
| Work-order transitions | Existing transition and assignment actions retain behavior; central capture includes related status history; scheduler identifies System | Required-event test asserts actual before/after status; assignment/concurrency and scheduler tests |
| Readings | Existing reading creation gains safe value/date changes and rejection capture | Reading-correction test creates and bills actual readings; failed-operation test rejects an invalid target |
| Reading corrections | New manager-only append-only sequence with required reason, previous/effective values and expected sequence | Correction test covers authorization, validation, competing requests, history, billing and immutability |
| Billing runs | Existing transactional issuance and idempotent retry behavior retained | Required-event test proves one issuance audit after a retry |
| Statements | Each generated statement now has its own issuance record; existing overdue changes are centrally enriched | Required-event test compares issuance-event count with statement count |
| Payments | Existing simulated-payment operation gains structured capture without adding a payment gateway | Required-event test proves one payment event after an idempotent retry; failed-operation test |
| Announcements | Existing authoring/publishing/expiry paths gain complete records; scheduler uses a unique per-run correlation | Required-event, failed-operation and scheduler rollback/recovery/expiry tests |

## Focused regression evidence

The following SQL-backed tests are in `backend.Tests/AuditTrailTests.cs`:

- `AuditMigrationPreservesLegacyRecordsWithoutInventingHistoricalFields`:
  migrates down to the previous schema, inserts a legacy row, reapplies the
  migration, verifies original values and honest Unknown defaults, and checks
  that the EF model has no pending changes.
- `ReapplyingUnchangedLeasePreservesSuccessfulNoOpAndUnchangedValues`:
  preserves a successful unchanged-value submission. The existing row-version
  check still writes a Modified row with equal before/after values.
- `RequiredAuditFamiliesCaptureActorEntityChangesOutcomeAndCorrelation`:
  exercises actual API mutations and the scoped audit API, checks the required
  fields, idempotency, text redaction, and resident/outsider denial.
- `FailedImportantOperationsSurviveRollbackWithoutClaimingCommittedChanges`:
  exercises seven rejected important operations; verifies durable failure
  records without success events, status history, or issued statements.
- `FailureAfterCommitDoesNotMisrepresentPersistedChangesAsRolledBack`:
  commits an actual SQL lease change, injects a later request failure, and
  verifies both correlated records plus `committed: true`.
- `ScheduledAuditUsesSystemAndPerRunCorrelationAndPreservesFailureAfterRollback`:
  injects a SQL failure on the scheduler's second save, proves the first save
  rolled back, verifies an independent failure record, removes the test trigger,
  and proves recovery and different publication/expiry correlations.
- `ReadingCorrectionsAreAppendOnlyConcurrentSafeAndDriveBilling`:
  two competing corrections yield one creation and one conflict; original
  reading stays unchanged; corrected consumption changes charges and invalidates
  the old preview fingerprint; issued periods block further correction; SQL
  update/delete and EF mutation attempts are rejected.

Additional existing tests were extended:

- `LocalAdminRequiresPasswordAndCsrfAndCanLogOut`: successful sign-in plus
  password/CSRF failures, anonymous rejected actor and no password leakage.
- `FailureAfterLocalSignInCommitPreservesTheCommittedSessionAndAudit`: invokes
  the actual local sign-in controller, injects a later response failure, and
  verifies the committed SQL session and both correlated audit outcomes.
- `ValidServerSideCodeFlowIssuesTokenFreeCookieAndRequiresCsrfAndLogoutRevocation`:
  successful synthetic Microsoft sign-in, account attribution and correlation.
- `ServerSignInRejectsInvalidProviderIdentityWithoutIssuingSession`:
  nine invalid-provider variants produce failure records without provider code
  leakage or sessions.
- Work-order assignment tests now distinguish successful events from newly
  required rejected-attempt events rather than treating every record as success.

The frontend test in `frontend/src/audit.test.tsx` verifies every displayed audit
field, UTC conversion, correct paginated API route, legacy-field explanation,
and literal rendering of markup in a change set.

## Commands and outcomes

| Command | Result |
|---|---|
| `.\scripts\Test-Backend.ps1 -KeepResults` | PASS; 141 tests, 0 failures, real SQL Server 2022 |
| `dotnet build backend/backend.csproj --configuration Release --artifacts-path /src/artifacts/audit-build -p:OpenApiGenerateDocuments=true -p:OpenApiDocumentsDirectory=/src/artifacts/audit-openapi` in the .NET 10 SDK container | PASS; zero compiler warnings/errors |
| `npm run lint` | PASS |
| `npm run format:check` | PASS |
| `npm run typecheck` | PASS |
| `npm test` | PASS; 130 tests in 12 files |
| `npm run test:server` | PASS; 4 tests |
| `npm run api:check` | PASS; generated contract/client synchronized |
| `npm run build` | PASS; production Next build |
| `npm test -- src/audit.test.tsx` after final viewer copy change | PASS; 1 test |
| `.\scripts\Test-RancherGuard.ps1` | PASS; 7 cases, no containers started |
| `git diff --check` | PASS |

Frontend commands run from `frontend`. This machine has Node 26.13.0; CI pins
Node 24.22.3. Process-local `NODE_OPTIONS=--no-experimental-webstorage` was used
so Node's native web-storage implementation does not displace JSDOM in the test
environment. No application or machine configuration was changed.

Backend verification uses .NET 10 in an isolated Rancher-hosted container and
real SQL Server 2022, not an in-memory EF substitute. The script owns and cleans
its uniquely named test containers/network. Dependencies use the existing CFS
configuration; no dependency manifest or lockfile change is required.
Final local TRX:
`artifacts/tests/_c8e40f8b047b_2026-12-08_18_09_06_net10.0.trx`.
All frontend checks were repeated successfully against the final source.

## Viewer evidence

![Audit viewer with synthetic successful and rejected records](evidence/m7-01-audit-viewer.png)

This screenshot is a browser rendering of actual tested `AuditPage` markup and
repository CSS with synthetic records. The test exports HTML when
`AUDIT_CAPTURE_HTML` is set; a task-owned headless Edge instance rendered and
captured it. It verifies presentation, not a deployed browser-to-API session.
The screenshot visibly labels that boundary. SQL integration tests separately
exercise the actual audit API and its authorization.

## Migration, privacy, and release boundaries

Migration `20261208174303_StructuredAuditRecords` adds four nonnullable audit
columns with honest historical defaults and creates ReadingCorrections with
foreign key, nonnegative/reason/sequence constraints, a unique reading/sequence
index and an immutable SQL trigger. Existing history is not fabricated.

The correction path was necessary to cover a required event that the product
could not previously perform. It preserves original readings and issued
statements, uses the existing building lock, and applies corrected values to
future validation and billing. It does not introduce plausibility policy.

Safe scalar allowlists deliberately exclude credentials, tokens, session IDs,
binary contents, and unrestricted free text. Text changes are marked redacted;
the manager-only correction history retains its required reason. Unverified
building scope from rejected requests never grants access to another building's
failure records. Existing audit immutability and authorization remain in force.

Failure writes have an independent bounded timeout; persistence errors are
logged at Critical and surfaced. A database outage can prevent durable audit
storage and is not reported as a successful audit write. A known committed
operation followed by a response failure retains its success event and a
correlated failure, rather than falsely claiming rollback.

No production database was modified. Apply the migration through the normal
reviewed deployment process with a verified backup. Rolling back this migration
drops correction history and added audit fields: it is data-destructive, not a
routine rollback. After recorded corrections exist, an older application would
also ignore effective values. Prefer a forward fix or a coordinated application
and database restore reviewed by the data owner.

Capture is application-owned; arbitrary external SQL writes are not covered.
Database-owner/design approval remains a human review item under Proposed
ADR 007. Full M7-03 filtering, a real-tenant sign-in, deployment smoke testing,
merge approval, and issue closure are not claimed by this report.

## AI assistance and effort log

GitHub Copilot CLI materially assisted repository/requirement inspection,
pre-implementation specification and ADR, implementation, migration and contract
generation, regression tests, UI evidence, and this report. Verification used
real SQL and the existing full frontend checks, not only generated examples.
Intermediate failing test runs were investigated and corrected; the command
table above records the final evidence, not an assertion that the first attempt
passed. No human-hours estimate is inferred from automated runtime.
