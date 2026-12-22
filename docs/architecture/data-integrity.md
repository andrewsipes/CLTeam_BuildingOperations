# DB-C03: relational integrity and lease transaction proof

Requirement: [DB-C03 (#110)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/110).
This is the persistence evidence for the existing
[M3 lease invariant](../specs/m3-occupancy-and-leases.md), not a second lease
product story or an implementation of new lifecycle states.
Implementation base: `preview` at `31e900b432c1cd1c288ec0a58f8fc29479dd99de`;
`main` comparison: `aab77de6d2835ee912275f60838b47f1be38e484`.
The existing lock protocol, rowversions, API error contracts, nullable legacy
scope and immutable financial history are extended rather than replaced.

## Schema and enforcement

The [model/dictionary](data-model.md) retains 33 tables, 223 columns,
39 foreign keys and 49 secondary indexes. There are now two explicit composite
alternate keys and 20 named CHECKs. Required columns, primary keys, rowversion
tokens, restricted deletes, uniqueness and the existing 14 CHECKs remain intact.
The [generated migration](../../backend/Migrations/20261209143434_IntegrityConstraints.cs),
designer and snapshot are generated from
[OperationsDbContext](../../backend/Shared/OperationsDbContext.cs).

| Boundary | Database mechanism and representative proof |
|---|---|
| Row identity and required data | PKs and NOT NULL; raw duplicate building ID and null building name are rejected. |
| Parent existence and deletion | Restricted FKs; orphan unit/household leases, invalid notification accounts and referenced-building deletion are rejected. |
| Business uniqueness | Existing unique indexes; duplicate floor numbers, global null-scoped role grants, occupancy-per-lease, reading dates and outbox keys are rejected. Existing payment retry tests cover actor/idempotency uniqueness. |
| Ancestor scope | New `Units(Id, BuildingId)` alternate key and replacement composite work-order/unit, meter/unit and announcement/floor FKs. Valid individual IDs from different buildings are rejected. Existing unit/floor composite scope is retained. |
| Optional scope targets | Null meter units and announcement floors remain valid for building-wide records. Direct building FKs still require their building. Nullable legacy person/household scope is not removed. |
| Dates and numeric bounds | Existing date, rent, geometry, reading/correction, tariff, billing, payment and attachment checks are exercised through raw SQL, independently of HTTP validation and EF write guards. |
| Integer enum domains | Six new checks cover work-order status/priority, history status, SLA priority, configuration kind, allocation and optional announcement role. Existing role scope already constrains role ordinals. Enum extensions now need a schema migration as well as code. |
| Historical writes | Existing SQL triggers/EF guards are unchanged. The full suite includes raw-SQL immutability, versioned amendments, issued-history protection and transactional move-in rollback. |

No new rule is inferred for ownership shares, credit balances, arbitrary event
strings, JSON structure, or optional product features. Category-kind eligibility,
account roles, household scope, occupancy-within-lease, measurement monotonicity,
payment remaining balance and snapshot totals still require the documented
application boundary. These are not falsely described as SQL CHECKs.

## Lease non-overlap boundary

Every API writer adding or changing a reservation uses the lock and
half-open predicate in [LeaseRules](../../backend/Modules/Occupancy/LeaseRules.cs):
lease creation, resident move-in, amendment, reactivation and draft activation.
Creating a draft does not reserve dates. Activation takes the unit lock before
re-reading the draft, then applies the same overlap check before promoting it
to a lease and deleting the draft in the same transaction. A conflict leaves
the draft intact.
The unit's residential/common-area classification is read under the same
guard by draft creation, activation, direct creation and move-in. A unit
update holds the guard across the classification check and commit, so it
cannot miss a draft moving into `Leases` or race a new draft into common space.

Renewal creation and activation validate the predecessor under the unit lock.
A renewal draft makes no reservation. Activation preserves its predecessor
and new terms, then applies the same non-overlap predicate. Cancellation
retains the draft and is mutually exclusive with activation under that lock.
Termination takes the billing-building lock first, then the unit lock, and
cannot shorten an issued boundary. A valid occupancy adjustment and the
lease termination commit together.

The worker takes the jobs lock, then the unit lock to recheck eligibility
for natural ending. The unit lock serializes the marker with amendments and
termination. Repeated ticks skip ended rows; an amendment cannot reopen
one. `Until` still releases the reservation without waiting for the worker.

1. Begin an explicit SQL transaction. The helper now throws
   `InvalidOperationException` if this precondition is missing or isolation is
   not `ReadCommitted`, `RepeatableRead` or `Serializable`. Current API writers
   use the default `ReadCommitted`; dirty-read and snapshot transactions are
   rejected because they could miss committed or rolled-back conflicts.
2. Lock the target `Units` row with `UPDLOCK, HOLDLOCK, INDEX([PK_Units])`
   through the shared `LockUnitAsync` guard. The parent row exists even when
   the unit has never had a lease. Occupancy writers use the same guard.
   Pinning the primary-key index prevents covering-index plan choices from
   splitting writers across different index-key locks.
3. Check non-cancelled leases using the half-open intersection predicate
   `existing.From < requested.Until AND existing.Until > requested.From`.
   An amendment excludes only its own lease ID.
4. Insert/update the lease and dependent successful changes, then commit while
   still holding the lock. A conflict throws `lease_overlap` and rolls back.

The unit lock serializes competing writers. After the winner commits, the
waiter checks the committed interval and rejects the overlap. If the first
writer rolls back, the waiter may succeed. Locks for different units do not
become one global reservation lock. Adjacent intervals are legal; cancelled
rows do not reserve an interval, but reactivation must recheck it.

Cancellation only removes a reservation and does not require the availability
guard. Existing rowversion and billing-history rules remain in force.
The date index is a query aid, **not an exclusion constraint**. Arbitrary SQL,
imports, privileged callers or ad hoc `DbContext.SaveChanges` that bypass this
protocol can still insert overlaps. All future writers must use the same
transaction protocol; do not grant an unreviewed alternate write path.

## Test evidence and edge cases

[IntegrityTests](../../backend.Tests/IntegrityTests.cs) issues invalid raw SQL
and checks the actual SQL error number plus the intended constraint name.
Positive writes and live constraint metadata verify valid nullable targets and
that CHECKs/FKs are enabled and trusted. Pending-model validation detects an
out-of-sync migration snapshot.

[LeaseIntegrityTests](../../backend.Tests/LeaseIntegrityTests.cs) uses separate
SQL connections/transactions. The controlled race queries
`sys.dm_exec_requests` to prove that the waiting session is blocked by the
holder before inserting the first lease row or releasing the transaction;
`sys.dm_tran_locks` also verifies the held primary-key index lock.
The test does not infer contention from
`Task.WhenAll` or a fixed sleep. Both commit and rollback paths are tested.
This proof requires DMV access, supplied by the isolated test SQL administrator;
the application runtime does not need that permission.

The tests cover identical, left/right partial, contained, enclosing and
same-start/same-end overlaps; adjacency in both directions; cancelled rows;
zero/reversed periods; SQL date extremes and zero rent; missing transactions
and unsafe isolation; empty units;
different-unit independence; and HTTP races
between create, move-in, amendment and reactivation. Move-in races also assert
no orphan person, household, membership or occupancy rows. Existing tests retain
common-space rejection, stale-version conflicts and issued-period restrictions.

These are representative, reproducible boundary tests, not a claim to enumerate
every possible input or every production isolation/permissions configuration.

## Migration and existing data

The migration replaces three FKs/indexes, adds the unit alternate key and six
CHECKs, and changes no column values. SQL validates existing rows; an invalid
cross-building reference or enum value fails the migration instead of silently
repairing, deleting or reclassifying data. EF applies these operations in one
migration transaction.

The upgrade tests migrate a disposable seeded database to the previous version,
then verify both valid upgrade and invalid-row failure. They assert the failed
migration is not recorded, the invalid row is untouched, and an explicitly
corrected row allows a subsequent successful upgrade. This also exercises Down.
Down restores the old FKs/indexes and removes only the newly added protections;
it cannot restore application-level correctness for writers that bypass rules.

Before deploying, back up the target database, stop application/import writers,
and rehearse the migration against a restored copy with the normal migration
identity. Inspect existing work-order/unit, meter/unit and announcement/floor
building equality and the six enum domains. If validation fails, review the
specific offending records and approve corrections; do not disable constraints
or run an automatic data-cleanup script. No live application database is changed
by the test commands below.

## Reproducible validation options

Run from the repository root with Rancher Desktop running. On this workstation,
use `$env:DOCKER_CONTEXT = 'default'` in the current terminal; do not change the
global Docker context. The runner retains its Rancher guard, creates a uniquely
named SQL container/network, creates a disposable database for every test, and
removes only its own resources. NuGet restores use the repository CFS feed.

```powershell
# Focused DB-C03 SQL constraints, migration and lease-boundary tests.
.\scripts\Test-Backend.ps1 -Filter 'FullyQualifiedName~Integrity' -KeepResults

# Broader existing lease/move-in regression tests as well.
.\scripts\Test-Backend.ps1 -Filter 'FullyQualifiedName~Integrity|FullyQualifiedName~Lease|FullyQualifiedName~MoveIn' -KeepResults

# Complete backend suite, including build analyzers, API and real-SQL tests.
.\scripts\Test-Backend.ps1 -KeepResults
```

Expected: all selected tests pass; SQL conflicts are asserted test outcomes,
not runner failures. TRX files are written under ignored `artifacts/tests`.
`-Filter` is optional and forwards the standard `dotnet test` expression
unchanged; omitting it preserves the existing full-suite behavior.

## Verification performed (2026-12-09)

| Check | Result |
|---|---|
| `.\scripts\Test-Backend.ps1 -KeepResults` | 231 passed, including the primary-key lock assertion and all existing backend regressions. |
| `.\scripts\Test-Backend.ps1 -Filter 'FullyQualifiedName~Integrity' -KeepResults` | 78 passed after rebuilding the final code, including the two unsafe-isolation rejection cases added after the full run. |
| `.\scripts\Test-RancherGuard.ps1` | 7 guard cases passed; no containers started by this guard test. |
| Snapshot/dictionary/ERD comparison | 33 tables, 223 columns, 39 FKs/cardinalities, 49 indexes and 20 CHECKs matched; 116 relative links resolved. |
| Mermaid rendering | All three SQL ERDs rendered successfully with Mermaid CLI 11.12.0. |

Both backend runs used real SQL Server 2022 and build analyzers through the
isolated runner. TRX evidence is retained in `artifacts/tests`; it is generated
local evidence, not tracked source. No live application database was migrated.
