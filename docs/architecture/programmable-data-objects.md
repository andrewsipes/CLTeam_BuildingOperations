# DB-C06: programmable SQL reconciliation objects

Part of [DB-C06 (#113)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/113).
Design and local verification: 2026-12-22. Preview was refreshed at
`3f5b8c7eb0c673d9e1300448ad39e7556d096342`; Main was compared at
`ff238f44d617d909114a0ce756c59c028f24e952`, not merged.
All 254 project items were inspected for applicable requirements, including
completed DB-C01-C05, BE-C09 and M6-04, open DB-C09/ARC-02/ARC-03, and
the M5/M7 financial/reporting criteria. The only open implementation PR
found was BE-C01 #368; this change adds no module import or API-style change.

## Requirement-to-evidence map

| Requirement | Delivered object / canonical script | Automated real-SQL evidence |
|---|---|---|
| At least two procedures/functions | Inline table-valued functions `dbo.StatementBalancesForBuilding` and `dbo.OutstandingStatementsForBuilding` in [the forward migration](../../backend/Migrations/20261222193000_StatementReconciliationObjects.cs) | Building scope, composability, null/unknown scope, due-date boundaries, paid/zero/credit exclusion in [ProgrammableDataObjectTests](../../backend.Tests/ProgrammableDataObjectTests.cs) |
| A view | `dbo.StatementBalances` in the same migration | Exact totals, independent payment aggregation, no line fanout, empty data, retained historical identity, rejected total updates and large sums |
| A trigger | Reuse `TR_Payments_AuditCapture` from [HybridAuditCapture](../../backend/Migrations/20261213160000_HybridAuditCapture.cs); no duplicate capture | New multi-row payment/transaction rollback test; [HybridAuditTests](../../backend.Tests/HybridAuditTests.cs) also cover explicit correlation, metadata rejection, context cleanup, scope and failed writes |
| Object scripts and passing database tests | Versioned Up/Down plus frozen EF target-model designer; no model/snapshot change | Empty database, populated upgrade/down/re-upgrade, full retained-row comparisons including rowversions/audits, repeated EF-generated idempotent script |

Two functions meet the combined procedures/functions count; no artificial
write procedure or second audit trigger is added simply to increase counts.
The existing trigger is production migration code, not a test-only trigger.

## Why these operations fit

These are additive, read-only reconciliation query surfaces for the existing
M5 financial records and M7 reporting patterns. They are not new HTTP endpoints,
frontend database access, a materialized balance cache, a billing engine, or a
replacement for the authorized EF queries in the API. Operators can compare
issued totals and payments without reconstructing the join in every diagnostic
query. No new application call site is claimed: existing API/worker behavior
stays unchanged. Future API use must retain its own caller authorization.

The view has one row per issued statement. It joins the immutable billing run
and aggregates Payments by StatementId **before** joining, so multiple statement
lines or payments cannot multiply the charge. Lines are intentionally not joined:
the issued Statement.Total is authoritative, not a recalculation of charges.
Unpaid statements have Paid=0. Balance=Total-Paid is not clamped; privileged SQL
overpayments remain visible as credits. Payment sum uses decimal(28,4), and
balance decimal(29,4), preserving four-place stored statement precision and sums
larger than one decimal(18,4) amount. An out-of-range conversion fails explicitly
rather than silently rounding or returning an invented default. Payments still
require positive two-place amounts under the unchanged SQL CHECK.

The building function uses equality to the explicit building ID from BillingRuns.
Null, empty or unknown IDs do not mean "all buildings". This is a query parameter,
**not proof that the caller may see that building**. The second function returns
only positive current balances whose immutable DueDate is strictly before @AsOf;
DaysPastDue is the date difference. Due today is not overdue. Null @AsOf returns
no rows. There is no implicit server clock, stored Overdue flag filter, timezone
conversion or ordering guarantee. Callers must provide the intended calendar
date, sort results, and apply bounds/pagination when needed.

**@AsOf evaluates due-date eligibility, not historical balance.** Payments are
summed as currently recorded, including payments after the supplied date. These
objects must not be used as an accounting period-end reconstruction. No new
historical balance contract is introduced.

UnitId and HouseholdId remain the identities saved on the statement. There is
no current-lease join, contact projection or active-unit filter: archiving a unit
does not erase its issued debt. This follows retained-history behavior and does
not grant former residents new API access.

## Persistence, deployment and security boundaries

The [ERDs](data-model.md), [dictionary](data-dictionary.md),
[transaction/pooling boundary](sql-transactions-and-pooling.md) and
[Proposed ADR 002](../adr/002-database-engine-and-hosting.md) remain authoritative.
No table, column, relationship, index, EF entity or snapshot changes.
The [indexing rationale](index-tuning.md) retains its dated measured evidence;
the new queries have correctness tests, not workload-performance certification.
Existing Payments(StatementId), Statements(BillingRunId, UnitId) and
BillingRuns(BuildingId, From, Until) access paths are reused.

The forward migration creates the view before dependent functions; Down drops
them in reverse order. DDL uses a nested batch so EF's idempotent migration
history guards can execute CREATE VIEW/FUNCTION legally. A test executes the
generated upgrade script twice over populated data. Frozen designer metadata
is generated from the immediately preceding designer with only migration/class
identity replaced, because the EF model is unchanged. Integrated source files
remain byte-for-byte unchanged.

No runtime grants, EXECUTE AS, signed modules, credentials, secrets, external
destinations or SQL login are introduced. Existing schema SELECT permission
covers these read objects; a separate grant is not required for inline TVF
SELECT. A database identity already allowed broad table reads can read the view;
the view is not row-level security. DB-C09 least-privilege work and approved
hosted migration batches are not expanded. The migration identity still owns
DDL. Review schema locks/rollout before deployment. Development validation uses
only disposable databases, never the retained localhost:8090 application.

Readers get normal database isolation semantics, not a multi-query snapshot or
a serialization guard for payments. All payment authorization, idempotency,
statement locking, overpayment rejection, immutable history, correlated audit
and outbox writes remain application/SQL controls already in place. The reused
audit trigger adds records in the writer's transaction: rollback removes both;
it cannot record a rejected external transaction independently.

Threat-model maintenance: I1/E1 remain caller/building authorization concerns,
R1 remains correlated append-only audit with privileged-DBA limitations, and D2
includes unbounded direct reporting-query cost. Existing backend/operations
owners retain these risks; this is not a new threat-model acceptance or a new
claim that direct SQL is safe for untrusted callers. See [the model](threat-model.md).

## Verification

Run from the repository root with the existing Rancher engine:

```powershell
.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~ProgrammableDataObjectTests|FullyQualifiedName~DatabaseAudit|FullyQualifiedName~ProvisionedApplicationCanUseDataButCannotChangeSchemaOrImmutableHistory'
.\scripts\Test-Backend.ps1 -KeepResults
.\scripts\Test-MigrationPolicy.ps1 -BaseRef origin/preview
```

Local focused result: **15/15 passed**, SQL Server 2022 and the existing pinned
.NET 10 SDK, runtime 10.0.16. Retained result:
`artifacts/tests/_63f5f2101914_2026-12-22_19_36_38_net10.0.trx`.
The helper creates/removes its own network and SQL container; synthetic data
and generated test results are not release/hosted evidence.

Full serial backend result: **506/506 passed**, with analyzers enabled and no
skipped tests, retained in
`artifacts/tests/_9ccb8ad5848b_2026-12-22_19_46_24_net10.0.trx`.
An earlier full run was discarded after an overlapping local build temporarily
removed `backend.deps.json`; the complete serial rerun above is the accepted
regression evidence, not that interrupted run.

Migration policy passed for **25 versioned migrations**, with integrated
history unchanged. Both changed C# projects passed explicit
`dotnet format whitespace <project> --no-restore --verify-no-changes --include <changed-files>`
checks inside the existing pinned SDK image, including the untracked migration,
designer and acceptance tests. The frozen target model matches the previous
designer except migration/class identity. All **244 relative documentation
targets** resolved. These checks do not claim new execution-plan measurements.
The API-conventions checker also passed against the refreshed Preview baseline:
131 operations, zero check failures, and 39 existing success-metadata gaps.
There is no API contract change, and this result does not resolve or conceal
those pre-existing documentation gaps.

Seven new acceptance tests cover the three new objects and reused payment
trigger. The seven selected existing trigger regressions and provisioned-runtime
permission test pass too. An attempted total update through the view is rejected
without changing retained rows or audit records. Early test
runs correctly rejected fixture violations of billing-period uniqueness and
two-place payment amounts; the fixture was corrected without weakening SQL
constraints. This evidence does not close parent M5/M7 requirements, DB-C09,
authorize a hosted migration, accept an ADR, or close the task.
