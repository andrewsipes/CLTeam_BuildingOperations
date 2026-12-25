# BE-C01: API style and domain module boundaries

Work item: [BE-C01 #97](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/97).
Decision: [ADR 001](../adr/001-controller-modular-monolith.md), **Proposed**.

## Inspected baseline and scope

Reviewed 2026-12-22 against refreshed Preview
`3f5b8c7eb0c673d9e1300448ad39e7556d096342` and Main
`ff238f44d617d909114a0ce756c59c028f24e952`. Work branch:
`be-c01-api-module-boundaries`, created at that Preview revision.
Main was compared, not merged. Preview already contains BE-C08/PR #366
and DB-C05/PR #365; retain their worker/locking and indexing corrections.

All 254 board items were retrieved. Applicable completed work remains binding:
ARC-01 modular monolith, BE-C02 API conventions, BE-C03 OpenAPI, BE-C04
authorization, BE-C05 safe validation/errors, BE-C06 transactions, BE-C07
cache and BE-C08 worker semantics. ARC-02's broader application/adapter split,
ARC-06's full diagram set and ARC-07's team-authored decision set remain
separate. No overlapping BE-C01 PR was found.

This is retrospective documentation of existing runtime structure plus new
architecture tests, not a claim that previously missing decision evidence
had already been approved. No product behavior is being rewritten.

## Runtime and solution structure

```text
frontend/                       Next.js presentation; API/proxy access, no SQL
backend/backend.csproj          ASP.NET Core Web SDK, net10.0, single backend
  Program.cs                    Composition, middleware, operational endpoints
  Modules/
    Identity/                   M1 identity/access, personal preferences/config
    Properties/                 M2 inventory, floor layout and unit projections
    Occupancy/                  M3 households, ownership, leases and occupancy
    Maintenance/                M4 repair lifecycle, SLA and related content
    Billing/                    M5 meters, corrected readings, charges/payments
    Communications/             M6 announcements/inbox; M7 audit/export HTTP
    Dashboards/                 M7 caller-scoped cross-domain read projections
  Shared/                       Explicit shared model, persistence and services
  Migrations/                   One versioned EF model/history, not per-module DBs
backend.Tests/                  Domain, architecture and real-SQL/API tests
```

The two SDK project files are the current build structure; no `.sln` is
required by the existing build/test scripts. Business HTTP endpoints use
MVC controllers (`AddControllers`, `MapControllers`, `[ApiController]`).
`/health/live`, readiness and OpenAPI mapping are host/infrastructure
exceptions. .NET 11 and an associated adoption ADR are not needed.

## Ownership and allowed collaboration

| Code owner | Responsibilities and permitted imports from other modules |
|---|---|
| Identity | Accounts, roles, local sign-in and person contact contracts. Imports no other module types. |
| Properties | Inventory/layout writes and authorized unit-summary queries. Imports Occupancy `LeaseRules` for the established building/unit lock protocol; Billing `MeterReadQueries` and its `ReadingView` result for latest-correction projections. |
| Occupancy | Household/member/ownership, draft/effective leases, move-in and occupancy. Imports Identity `PersonRequest`, `UpdatePersonRequest`, `PersonCreatedResponse` for the scoped person directory/writer; it never invokes Identity controllers. |
| Maintenance | Work-order transitions, assignment, comments/notes/attachments. Imports Occupancy `LeaseRules` only for the existing unit/archive guard. |
| Billing | Metering/corrections, tariffs, issued statements and simulated payments. Imports Occupancy `LeaseRules` only for the existing unit/archive guard. |
| Communications | Announcements, recipient inbox, SLA settings and authorized audit/export projections. Imports no other module types. |
| Dashboards | Authorized, read-only aggregates and job-health presentation. Imports no other module types; personal dashboard layout storage/API is Identity-owned. |

These are **seven code modules**, not seven independent processes or seven
independently committed units. DTOs and helpers are contracts by explicit
agreement, not permission to import every public type in their namespace.
`LeaseRules` includes persistence-aware guards; do not describe it as a
pure domain-only assembly. Billing calculation and maintenance transition
rules remain separately testable without HTTP/SQL adapters.

All modules may use the existing shared kernel/services:

- `Entities` / `OperationsDbContext`: one relational model, with the
  [M1-M7 ownership/access-pattern matrix](data-model.md#module-coverage-and-access-patterns)
  and [dictionary](data-dictionary.md) as the storage contract.
- `Access`, current-account/session and building policies: server-side
  authorization; a module name or direct entity reference never grants access.
- `Changes`, audit/outbox, cache and error infrastructure: preserve atomic
  writes, post-commit invalidation and safe error/correlation contracts.
- The worker coordinates multiple domains inside one transaction.
  `ScheduledOperations` may invoke Billing's statement lock; API metadata and
  bootstrap code also intentionally know module types. Shared is an explicit
  orchestration/composition exception, not evidence of a pure dependency DAG.

Do not call/inject another controller, issue loopback HTTP calls to another
module, copy financial/lifecycle rules into the frontend, create an alternate
DbContext/migration history to bypass the shared unit of work, or bypass
resource authorization because the caller already authenticated.
New imports require an explicit ownership/contract review and matching
updates to this table, ADR 001 and the architecture test policy.

## Enforcement, failure modes and limits

[ModuleBoundaryTests](../../backend.Tests/ModuleBoundaryTests.cs) uses MVC
controller discovery and compiled types/IL rather than source `using` text:

- Every discovered controller uses the controller API style and a declared
  module; new/misspelled/unowned modules fail instead of being silently ignored.
- Imports are type-specific. Fields, base/interfaces, parameters, generic
  arguments, return/local types and method operands are checked.
- Generated async state machines/lambdas are included; another controller
  cannot be hidden behind a field, generic container, static call or `typeof`.
- Billing calculation and maintenance transition logic cannot acquire
  web/EF/SqlClient/HTTP-client dependencies.
- A host-level [API contract test](../../backend.Tests/ApiContractTests.cs)
  checks the actual endpoint registrations in Testing, Development and
  Production: non-controller handlers are limited to liveness, readiness and
  OpenAPI. A new business Minimal API cannot silently bypass the selected
  controller style in those environments.

These are regression gates in the existing backend test suite, not a
security sandbox. Reflection, dynamic loading, raw SQL ownership, external
destinations and authorization correctness need their existing source,
integration and operational checks. A shared DbContext permits cross-module
reads and atomic workflows intentionally. This task does not claim ARC-02's
complete application/adapter separation, a new assembly boundary or separate
database grants per module.

[Contributor instructions](../../AGENTS.md) now require reading this contract
and keeping ownership, approved imports and executable checks synchronized.
A failing import check is not permission to widen the allowlist silently.

## Compatibility and architecture impact

No HTTP route/payload/error/status, OpenAPI/client type, authorization,
worker job, runtime package, persistence query, entity or EF model is changed.
The [API convention](api-conventions.md) and versioned OpenAPI remain the
compatibility baseline; existing gaps are not reset or declared complete.

The [data model](data-model.md), [dictionary](data-dictionary.md),
[index plans](index-tuning.md), [transactions](sql-transactions-and-pooling.md)
and [database ADR 002](../adr/002-database-engine-and-hosting.md) were assessed.
No ERD, normalization/embedding, PK/FK/column/index, SQL lock/transaction,
connection-pool, migration or deployment-order change is needed.
Existing shared-model trade-offs are documented above, not hidden by a
namespace-only claim of physical isolation.

The [SEC-01 threat model](threat-model.md) retains its authority and residual
owners: logical modules are not new trust/tenant boundaries. Backend
authorization, private data filtering, CSRF, audit and SQL protections remain
mandatory. No new ingress, identity, permission, secret, personal-data field,
integration or data flow is introduced. Human ADR/threat-model acceptance,
issue closure and deployment remain separate.

## Verification evidence

Verified locally on 2026-12-22 using the existing pinned .NET SDK container
(`10.0.405`, test runtime `10.0.16`). No new runtime or external dependency
was added.

| Check | Result |
|---|---|
| `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~ModuleBoundaryTests\|FullyQualifiedName~DomainTests\|FullyQualifiedName~ApiContractTests'` | **52/52 passed**, including all four new architecture/style checks, route validation in three environments, existing domain cases, and generated-versus-stored OpenAPI equality. |
| Temporary mutation: Billing directly references Identity's controller | Compiled import test failed with the exact forbidden controller type. |
| Temporary mutation: Billing's async method returns `typeof(Identity.PersonRequest)` after `Task.Yield()` | Compiled import test failed with the exact undeclared DTO type, proving generated state-machine bodies are scanned. |
| Temporary mutation: host maps `/api/v1/boundary-probe` with `MapGet` | Hosted route test failed and named that route; the three infrastructure exceptions remained allowed. |
| `dotnet format whitespace backend.Tests/backend.Tests.csproj --no-restore --include backend.Tests/ModuleBoundaryTests.cs backend.Tests/ApiContractTests.cs --verify-no-changes` in the pinned SDK | **Passed** after applying the repository's LF/whitespace formatting to the two changed C# files. |
| `node --test scripts\api-conventions.test.mjs` | **41/41 passed**. |
| `node scripts\check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md` | **Passed**, 131 operations compatible with the inspected Preview revision. The 39 existing success-metadata gaps remain visible and unresolved. |
| `.\scripts\Test-MigrationPolicy.ps1 -BaseRef origin/preview` | **Passed**, 24 versioned migrations; integrated history unchanged. |
| Relative Markdown file/directory target check across the five changed documents | **95/95 resolved**; the new data-model section anchor was also verified. |

Retained local TRX evidence under `artifacts\tests`:
`_16399ddb31e4_2026-12-22_18_18_28_net10.0.trx` records the expected
mutation failures; `_22daaa969045_2026-12-22_18_27_11_net10.0.trx`
records the final 52 passing tests after removing every mutation.
`git diff --exit-code -- backend\Program.cs backend\Modules\Billing\BillingCalculator.cs`
confirmed those production files are unchanged.

The test helper supplied isolated SQL Server infrastructure, but this selected
suite exercises architecture, domain logic and host/contracts, not a new
SQL workload, a deployed environment or browser acceptance. The full backend
and frontend suites were not rerun for this documentation/test-only change.
ADR acceptance remains with the engineer. Publishing this work in a commit
or PR does not constitute ADR acceptance, deployment or task closure.
