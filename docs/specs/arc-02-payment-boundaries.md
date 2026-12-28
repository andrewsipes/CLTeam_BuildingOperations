# ARC-02: simulated-payment application and adapter slice

- Spec author(s): Copilot-assisted draft; Ryan approved this bounded scope.
- Requirements: [ARC-02 #204](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/204),
  preserving [M5-09](m5-utilities-and-billing.md#m5-09-simulated-payment-records).
- Decision: [Proposed ADR 012](../adr/012-payment-application-boundary.md).
- Implementation/verification: implemented and locally verified; broader
  ARC-02 and human review remain pending. See the publication recheck below.

## Problem and users

The simulated-payment HTTP action currently owns authorization, validation,
SQL locks, retry handling, provider receipt creation and persistence. Separate
these responsibilities for this workflow without redesigning other billing
operations or introducing a real payment integration. One slice does not
complete application-wide ARC-02.

## Existing behavior and integration plan

Checked Preview `45756c85b6ac09f871b6c44616986e750c01c9e4` and
Main `ff238f44d617d909114a0ce756c59c028f24e952` on 2026-12-28.
The clean topic branch starts at that Preview revision. The board lists
ARC-02 Todo, BE-C01 In progress and ARC-01 Done; their applicable criteria
remain in force. [BE-C01 PR #368](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/368)
owns seven different files, including its module guard and documentation.
Ryan approved progressing within Billing without editing those files.
Retain module names and existing cross-module imports; integration must
still verify the pending guard. Initial scope approval did not authorize
PR creation or issue closure; the later publication approval is recorded below.

Reuse `Access`, `Changes`, `BillingLocks`, `BillingBalances`,
`ISimulatedPaymentProvider`, MVC validation and the central exception handler.
The application service uses workflow-specific ports, not EF/HTTP types.
The SQL adapter retains the existing queries and account-then-statement locks.
Pure payment rules retain the existing safe shared domain exceptions.
The controller retains request/response DTOs, annotations and HTTP mapping.

This spec is recorded before code changes in the same uncommitted worktree.
It is not a claim of a separately versioned pre-implementation AI-03 spec.

## Acceptance criteria (Given / When / Then)

- Given a manager, resident or unauthorized caller, when payment is requested,
  then existing authorization and manager/resident metadata rules still apply.
- Given an exact retry, when processed under the existing locks, then return
  the original payment without calling the provider, inserting or committing.
- Given a conflicting retry or insufficient balance, when payment is attempted,
  then retain the existing correlated conflict without a financial write.
- Given a new valid payment, when recording succeeds, then payment, success
  audit and outbox commit atomically; cache invalidation follows commit.
- Given a failing provider or persistence operation, when the application
  unwinds, then dispose the transaction, preserve the exception and do not
  commit a partial payment or success notification.
- Given the extracted service, when tested with in-memory port doubles, then
  orchestration can run without HTTP, EF Core or SQL Server (ARC-02).

## API contract (endpoints, payloads, errors)

Preserve POST `/api/v1/statements/{id}/simulated-payments`: MVC
`PaymentRequest`, 201 with Location and `{id,replayed:false,simulated:true}`,
200 replay without Location, and existing 400/401/403/404/409/422/500
ProblemDetails/correlation behavior. No ETag or idempotency header is added.
See [M5-09](m5-utilities-and-billing.md#m5-09-simulated-payment-records)
and [API conventions](../architecture/api-conventions.md).

## Data changes (entities, migrations, indexes)

None. Retain the same entity/EF model, keys, SQL, query predicates, order of
locks, transaction isolation, auditing, outbox and cache invalidation.
ERDs, dictionary, normalization, index/plan evidence and pooling remain valid.
This is relocation of access code, not index tuning or a new access path.

## Edge cases and failure modes

Preserve dual-role manager precedence, trimmed manager retry identity,
resident provider-managed metadata, future-date rejection, partial payments,
negative credit balances and serialization with adjustments/overdue work.
Do not retry provider calls or transactions automatically. The provider
remains local/synthetic; resilience for real network integrations is outside
this slice and does not become complete under BE-A05.

## Test plan

Add focused application tests using port doubles for authorization ordering,
exact retries, manager/provider receipts, conflicts and failure disposal.
Extend existing SQL-backed payment tests for provider and save failures,
then run existing payment, permission, credit/concurrency, audit, transaction
and generated-contract regressions through the isolated SQL harness.
Run ARC-08 against refreshed Preview and inspect the gap inventory.
No UI changes require new screenshots; hosted/real-provider acceptance and
application-wide layering remain unverified.

## Local verification (2026-12-28)

The agent executed these commands; Ryan approved scope but has not been
attributed independent execution or verification:

```powershell
.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~SimulatedPayment|FullyQualifiedName~BillingPreviewIssueAndConcurrentPayment|FullyQualifiedName~BillingCredits|FullyQualifiedName~BillingAdjustments|FullyQualifiedName~AdministratorPayment|FullyQualifiedName~AuditTrail|FullyQualifiedName~ScheduledOverdueRechecks|FullyQualifiedName~SharedSaveOwns|FullyQualifiedName~ApiContractTests'
.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~Simulated|FullyQualifiedName~RequiredAuditFamilies|FullyQualifiedName~FailedImportantOperations|FullyQualifiedName~FailureAfterCommit'
node --test scripts\api-conventions.test.mjs
node scripts\check-api-conventions.mjs --base origin/preview --report artifacts\api-conventions.md
```

- First backend run: 43/43 passed, Release build with analyzers. The
  generator-equality test confirms the stored OpenAPI still matches runtime
  generation, so no client/schema regeneration diff is required.
- Follow-up: 26/26 passed. These focused runs overlap; they are not 69 unique
  tests or a full-suite result. The first selector omitted manager/resident
  methods and the audit-family methods because their names did not match
  `SimulatedPayment`/`AuditTrail`; the second explicitly covers them.
- Added 14 application cases plus two SQL failure cases. SQL tests verify
  provider/save failures, no payment/success audit/outbox, independent correlated
  failure audit and successful reuse of the retry key. Existing tests verify
  manager metadata/forbidden scope, one provider call, conflicting retry,
  payment/credit/overdue serialization, and exact 201/200 bodies and Location.
- Corrected the SQL fault injection after inspecting the first successful
  test's log: a test-only Outbox trigger caused SQL 334 (OUTPUT restriction),
  rather than the intended THROW. The fixture now targets Payments, whose
  existing EF configuration disables OUTPUT; the follow-up log confirms
  SQL 51002 and rollback. No application/schema change was needed.
- ARC-08: 42/42 tests passed. The report uses checked Preview above and records
  135 operations, zero failures and 35 existing/unresolved success-schema
  gaps. Neither the checker nor generator equality proves complete legacy
  schema coverage or prose accuracy; the payment prose was compared with
  the preserved code and focused runtime tests.
- C# whitespace check: the initial container/project-mode check reported only
  Windows CRLF/LF mismatches. Applied the existing SDK's whitespace formatter
  to the ten changed C# files, then its folder-mode `--verify-no-changes`
  check passed. Folder mode avoids design-time project loading and does not
  claim analyzer execution; the backend runs above provide that evidence.

The formatter used the same SDK image pinned in the test helper:
`mcr.microsoft.com/dotnet/sdk:10.0.405-resolute@sha256:825d585ec4050d57b672947fb76ecd299c780d65142daada24b20b13cbadcca3`.
Inside the mounted repository, the formatter ran in folder mode
(`dotnet format whitespace /src --folder --include`), then in verification
mode with `--verify-no-changes`. Both commands' explicit include list
covered Program, BillingController, SimulatedPaymentProvider, the five new
Billing files and the two payment test files.

No dependency, runtime/toolchain pin, Docker/CI command, migration, SQL
definition, OpenAPI snapshot or generated client changed. Existing ERDs,
payment dictionary definitions and index rationale were compared with the
relocated queries: actor/key equality and statement sums retain their
existing indexes and lock order. No new plan measurement is claimed.
The seven files changed by #368 remain outside this slice.

## Publication recheck (2026-12-28)

Ryan authorized opening a PR for this branch at 14:22 local. The implementation
is already committed and pushed as `6d28d0577eeec86656730dde4383e54c8f142478`;
the agent preserves that commit rather than amending it.

Refreshed Preview is now `12278fa72746e982a37ef9c2ec2644654d99b07e`,
after merging PX-02 PR #373. Main remains
`ff238f44d617d909114a0ce756c59c028f24e952`. The intervening Preview changes
affect frontend view states, browser tests and their documentation/images;
they do not change this payment workflow, its SQL tests or OpenAPI contract.
ARC-02 remains In progress; BE-C01 and M5-09 remain In progress; the applicable
Done/closed ARC-01, BE-C06 and SEC-01 criteria were rechecked, not waived.

The agent reran both ARC-08 commands above against the refreshed Preview:
42/42 tests passed; the report still has 135 operations, 35 unresolved legacy
success-schema gaps and zero failures. The same pinned SDK folder-mode
whitespace verification passed for all ten changed C# files.
The historical 43/43 and 26/26 backend results above remain focused local
evidence; they are not a fresh full-suite result for the new target.
PR CI and #368's compiled-guard integration must be reported separately.
No issue closure, ADR acceptance, rebase or merge is authorized by publication.

## Open questions

Human approval of the ADR and broader ARC-02 rollout remain pending.
Keep the issue open. Recheck #368's compiled guard at integration; no claim
that avoiding textual conflicts alone establishes architectural compatibility.
