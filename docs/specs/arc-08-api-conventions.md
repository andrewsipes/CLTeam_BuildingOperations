# Spec: ARC-08 API conventions and contract checks

- Spec author: @andrewsipes with material GitHub Copilot CLI assistance.
- Work item: [ARC-08 / #208](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/208).
- Written 2026-12-13 before this task's implementation. Local changes only;
  no PR, commit, deployment, or issue closure is authorized by this spec.

## Problem and users

Contributors need one current description of the API contract and repeatable
checks for drift. Document existing behavior, including unsupported HTTP
headers, without changing application behavior or declaring legacy metadata
complete. Human review still owns policy and semantic correctness.

## Existing behavior and integration plan

Checked refreshed Preview `e5327bb930099c1c58d08156a8bd7b46b83968ac` and
Main `aab77de6d2835ee912275f60838b47f1be38e484`. Work starts from Preview
on `arc-08-api-conventions`; do not promote Main or mix in OPS-C08 PR #327.
The board lists ARC-08 as Todo. BE-C02 / #98 remains open; its
[merged PR #324](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/324)
already documents resource/status/paging conventions and adds representative tests.
Reuse that work rather than redesigning endpoints.

Reuse `ApiContract`, `ApiExceptionHandler`, `PageAsync`, the generated
`docs/openapi/v1.json`, `ApiContractTests`, SQL-backed `ApiTests`, and the
frontend `api:check`. Preserve the existing billing retry/rounding behavior in
the [M5 spec](m5-utilities-and-billing.md). No overlapping ARC-08 PR was open.

## Acceptance criteria (Given / When / Then)

- Given ARC-08, when reading the canonical conventions, then all eight topics
  have current behavior, limitations, and evidence links.
- Given a pull request, when CI runs, then a dependency-free contract check
  validates mechanical conventions and retains a coverage/gap report.
- Given a structural OpenAPI change, when no conventions or feature-spec
  update accompanies it, then CI fails; index-only edits do not satisfy the gate.
- Given an older target-branch contract, when an operation, accepted input,
  response shape, or security declaration changes incompatibly, then the
  conservative compatibility check fails with an actionable diagnostic.
- Given existing incomplete success metadata, when checking unchanged
  contracts, then report every gap; reject newly introduced gaps without
  falsely certifying the legacy ones.
- Given an API-affecting change, when an AI contributor implements it, then
  repository instructions require conventions, schemas, generated client,
  tests, and applicable specs to be updated together. Every change must assess
  impact, not mechanically touch unrelated documentation.

## API contract (endpoints, payloads, errors)

No runtime contract changes. ETag/precondition and Idempotency-Key headers
remain unsupported. JSON rowversion tokens and existing domain/payment retry
identities remain distinct. Preserve date-only versus offset timestamp values,
JSON numeric money, and billing-specific rounding without inventing currency.

The checker compares declared OpenAPI contracts, not server execution. It
reports missing success content metadata, enforces route/version conventions,
checks documented header boundaries, and detects conservative compatibility
risks, including referenced schemas. Description/example-only edits and
additive optional properties must not be classified as breaking.

## Data changes (entities, migrations, indexes)

None. Reviewed the [data model](../architecture/data-model.md) and
[dictionary](../architecture/data-dictionary.md): persistence, access paths,
rowversion, decimal precision, and date storage remain unchanged.
[Cache ADR 005](../adr/005-local-read-cache.md) remains applicable and does not
establish HTTP ETag support. No architecture decision is accepted or superseded.

## Edge cases and failure modes

Fail explicitly on invalid/missing Git baselines, malformed documents, broken
local evidence links, unresolved local references, and incompatible contracts.
Resolve local schema references with cycle protection; do not fetch external
references. Compare against the actual PR base, not stale Main. Dispatch checks
may use the checked revision as their baseline and must state that scope.
Security and authorization are not established by a schema comparison.

Legacy gaps remain tracked in the generated report; do not copy them into an
opaque suppression list. A newly documented legacy response is progress, not
an API break merely because its old schema was unknown.

**2026-12-14, Week 2 release:** The exact `v0.1.0` to Week 2 declared contract
transition is recorded in the [conventions](../architecture/api-conventions.md#week-2-release-transition-2026-12-14).
Only the pinned baseline, contract document, and diagnostic set qualify;
the report shows the differences rather than claiming backward compatibility.
Policy, metadata, documentation, and all other compatibility checks still
block on failure. This does not change application behavior or waive release
review.

**2026-12-15, M1-03 CI remediation:** reuse that same fail-closed mechanism
for the engineer-required contact inputs and existing building-person edit
version. The [M1-03 transition record](../architecture/api-conventions.md#m1-03-required-contact-transition-2026-12-15)
pins the actual target SHA, exact contract and all 27 diagnostics, retains
them visibly in the report, and documents consumer/data migration. Tests
verify that another base, even a description-only document change, a new
required input or a security change cannot reuse this record. Existing
legacy gaps stay reported. This changes neither runtime behavior nor the
data model/dictionary; human rollout review remains necessary.

**2026-12-21, Week 3 release remediation:** the maintainer approved an additional
[exact transition record](../architecture/api-conventions.md#week-3-release-transition-2026-12-21)
for actual Main `d6d2cd42d320769a2423d2a514f62be58f082e39` and the contract
at Preview `b58ed9a8b3ca8b3a314b2ceeba3209e09b3a9a41`.
The original target's parsed baseline and the 27 M1-03 diagnostics are unchanged;
the release contract also contains subsequent additions. Preserve both older
records, report every diagnostic and legacy gap, and reject another base,
description-only document change, additional required input or security change.
This changes checker evidence only, not runtime requirements or release approval.

## Test plan

Use Node's existing built-in test runner, with synthetic contracts and actual
repository inputs. Cover nested/reference/recursive schema changes, input and
response direction, headers/security, pagination/date/money policy, additive
changes, legacy/new gaps, error handling, and CLI exit/report behavior.
Run focused existing `ApiContractTests` for backend/OpenAPI generation.
Existing SQL-backed workflow tests remain the runtime evidence for filtering,
stale versions, errors, and retries; a report must not claim they ran merely
because their source exists.

## Local verification - 2026-12-13

- `node --test scripts/api-conventions.test.mjs`: PASS, 36 tests, including
  real-repository CLI/report checks and negative compatibility/policy cases.
- `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md`:
  PASS against `e5327bb930099c1c58d08156a8bd7b46b83968ac`; 105 operations,
  all 57 existing success-metadata gaps reported, zero check failures.
- `node --check scripts/check-api-conventions.mjs` and
  `node --check scripts/api-conventions.test.mjs`: PASS.
- `git diff --check`: PASS. Runtime/backend tests, the OpenAPI snapshot,
  frontend/client code, dependency manifests, and database model are unchanged.
- Backend validation is BLOCKED locally: `dotnet build backend.Tests/backend.Tests.csproj --no-restore --verbosity minimal`
  reports `NETSDK1045` because the installed SDK is 9.0.321 and the project
  targets .NET 10. An earlier no-output `dotnet test --no-restore` attempt is
  not counted as a pass. The local Docker daemon is unavailable, so no
  container-based substitute was run or started. Existing .NET 10/SQL CI
  remains required; CI had not run at this local-verification milestone.

The checker accepts the actual .NET numeric-string schema unions and existing
CSV export path. It does not erase those contracts to fit a simplified policy.
The same-change documentation gate checks that a conventions/feature-spec edit
exists, not that prose is correct; independent review still owns that judgment.

## Publication authorization - 2026-12-13

The engineer subsequently authorized a pull request into `preview`. Publish
only the ARC-08 changes on `arc-08-api-conventions`; do not promote Preview
to Main, add runtime header support, or close the issue. PR CI and independent
human review remain outstanding until their actual results are recorded.

## Open questions

Actual HTTP ETag and idempotency-header support, universal schema backfill, and
currency design are separate behavior changes requiring explicit scope.
ARC-08 records their present limitations. Full API semantic compatibility and
documentation accuracy still require independent human review.
