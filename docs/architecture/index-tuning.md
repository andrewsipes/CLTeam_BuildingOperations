# DB-C05: query indexes and measured execution plans

### M7-05 export admission (2027-01-01)

The authorized CSV path now checks Buildings.Id through its existing primary
key before querying work orders. The existing export still filters BuildingId,
orders CreatedAt and reads at most 10,001 candidates. The unchanged nonunique
WorkOrders `(BuildingId, Status, CreatedAt)` index supports its leading building
predicate but does not guarantee CreatedAt ordering across statuses or cover
the title projection; a sort/key lookup can remain. Model/snapshot and current
dictionary definitions were compared; no key direction, uniqueness, INCLUDE,
filter, constraint or migration changes.

The existence probe adds one read; it adds no per-write index/storage cost,
rollout DDL or transaction/pooling change. Real-SQL tests establish admission,
isolation and exact row-limit behavior, not new measured execution plans or
latency. Historical DB-C05 plans below remain dated evidence; no new index or
performance claim is based on these checks.

### PX-01 read-path amendment (2026-12-29)

This supersedes the older client-local date-filter statement below.
SQL applies authorized scope, optional filters, deterministic ordering,
Skip/Take and filtered counts for inventory, contacts and the four billing
tables. Existing ascending unique Units `(BuildingId, Number)` supports the
default building/number path; unique meter serial supports its default order.
Tariffs retain unique `(BuildingId, Utility, EffectiveFrom)` and BillingRuns
retain unique `(BuildingId, From, Until)`; neither is a universal match for
date/rate/issuance/cost ordering. Statements retain run/unit uniqueness and FK
indexes; correlated payment/adjustment sums use existing StatementId indexes.
Statement-unit metadata uses authorized statement existence, while utility
choices use distinct readable meter/tariff values.

No index/migration/EF snapshot or physical key order/direction, uniqueness,
INCLUDE or filter is changed. Optional substring search, contact group
predicates, nonleading date filters, counts and aggregate-balance/alternate
sorts can scan or sort; bounded responses do not establish bounded SQL CPU.
There is no speculative covering index, added per-write index storage, or
index rollout. Existing write/storage and transaction/pooling trade-offs remain.
SQL integration tests verify results/scope and money aggregates, not new
latency or actual execution-plan measurements. Historical DB-C05 plans below
remain dated evidence; obtain representative actual plans/IO before proposing
additional indexes for these optional paths.

### Statement-list projection (2026-12-23)

The authorized, paged statement list now selects BillingRuns.IssuedAt by its
primary key and independently sums payments and adjustments by StatementId.
This extends the existing adjustment-total projection without joining both
child collections (which would multiply rows and money). Existing StatementId
indexes support these lookups; no index or write-path changes are introduced.
Date filtering remains client-local after authorized metadata pagination.
SQL-backed list/detail checks cover empty sums, multiple payments/adjustments,
full settlement and later credits. These establish correctness, not a new
latency benchmark; historical DB-C05 measured plans remain dated evidence.

### M5-02 photo access (2026-12-23)

Optional photo bytes are not index keys or INCLUDE columns. Existing meter/date
and exact-period indexes remain unchanged. Reading-list projections fetch only
nullable PhotoContentType, not the varbinary payload; exact photo downloads use
the reading primary key plus meter ownership. Storing up to 2 MiB increases SQL
and backup storage/write volume; the binary may use off-row LOB pages. This is a
bounded local implementation, not a claim of measured photo-query performance.
Existing building-lock, append-only and transaction/pooling boundaries remain.

Part of [DB-C05 (#112)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/112).

## M3-08 private document lookup (2026-12-29)

`IX_LeaseDocuments_LeaseId` is unique and supports the exact lease-to-document
lookup and one-document invariant. `IX_LeaseDocuments_UploadedBy` is the
nonunique uploader FK index; neither index includes file bytes or uses a filter.
Each upload adds one bounded binary row and maintains both indexes. Existing
lease lists, lock order and pooling are unchanged. No execution-plan benchmark
or capacity claim is made for downloads.

## Selected M5 access-path amendment (2026-12-22)

StatementAdjustments adds ascending unique `(ActorId, IdempotencyKey)` for
actor-scoped retry lookup and its actor FK, and nonunique `(StatementId)`
for scoped history and sums. Neither has INCLUDE columns or a filter.
Each insert maintains both bounded keys plus its audit row; no history is
deleted. Independent statement/payment/adjustment aggregates avoid fanout.
Existing payment `(ActorId, IdempotencyKey)` and `(StatementId)` indexes
are reused for receipt history and retries; new nullable receipt metadata,
building terms and the run fingerprint add no secondary indexes. There is
no new performance benchmark or production Query Store claim: SQL tests
establish correctness/concurrency, not workload latency. The original paired
DB-C05 execution-plan evidence below remains historical and unchanged.

### M5-02 period uniqueness

M5-02 additionally creates unique `(MeterId, PeriodFrom, PeriodUntil)`,
filtered to both period dates nonnull. It enforces exact-period uniqueness and
supports the meter/period-start overlap probe; its remaining end predicate and
the legacy Date probe remain residual/application concerns, not exclusion-index
guarantees. Date uniqueness remains for boundary lookups. The extra bounded
index adds storage and insert maintenance per period-bearing reading; no
historical row receives fabricated period keys. No new measured plan claim is
made; SQL/concurrency tests verify correctness rather than performance.

### M5-01 metadata

Installation and measurement details add no query key, index or relationship.
The existing unique meter serial and `(MeterId, Date)` reading indexes continue
to support list/history and date validation under the same building lock.
The list projection now includes two extra bounded values; no new measured
performance or covering-index claim is made. Historical plans below are
unchanged evidence, not measurements of this amendment.

## DB-C06 additive reporting assessment (2026-12-22)

The [statement reconciliation objects](programmable-data-objects.md) add a view
and inline functions, not physical indexes or a replacement for existing
application queries. They group Payments by its indexed StatementId and join
the existing Statements/BillingRuns keys; building filters use the billing run.
No new per-write index storage/maintenance is introduced. Existing PK/FK/unique
indexes, transaction locks and the measured inbox/outbox replacements below
remain unchanged. The new queries have real-SQL correctness/large-value tests,
not new execution-plan measurements or production-performance certification.
Direct unbounded reporting still needs caller scope and capacity review.

## Plan and integration baseline (2026-12-22)

Branch `db-c05-index-tuning` starts at refreshed Preview
`7557909cb09389676b57fa0bec28c3fa25fa10e6`. Main was checked at
`d6d2cd42d320769a2423d2a514f62be58f082e39`. The complete 254-item
project board, related DB-C01-C06/BE-C06-C09 requirements, and open PRs were
reviewed. The only open PR was the separate Preview-to-Main release, #362;
there was no competing index implementation.

Reuse SQL Server 2022, EF Core migrations, the normalized M1-M7 model,
transactional outbox, recipient authorization, bounded pagination and SQL
regression harness. Preserve lease/building primary-key lock hints, all
unique keys, immutable history, repeat-safe jobs and existing API contracts.
Do not edit integrated migrations, reset a retained database, add a dependency,
alter deployment approval, or merge the release branch.

Before implementation, select ten actual query patterns below. Measure the
notification inbox and pending outbox against the real Preview schema before
adding any indexes, then replay identical queries/data after the forward
migration. Keep full actual XML execution plans, generated SQL, row counts,
logical reads and optimizer costs. Compare ordered results, not just speed.
Do not force index hints, clear a shared cache, or assert wall-clock timings.

The proposed changes are an account/time/ID covering inbox index and an
ordered filtered pending-outbox index, replacing their narrower predecessor
indexes only where the measured access paths justify it. Existing indexes
remain the preferred answer for already-supported patterns. Record empty,
tie-date, other-account, read-state and delivery-state behavior, and prove
upgrade/downgrade/re-upgrade retains rows and constraints.

This note was started before implementation in the uncommitted topic branch.
It is not a claim of a previously committed AI-03 qualifying spec, remote CI,
hosted rollout, production-scale benchmarking or human acceptance.

## Ten query patterns

Selection is based on application importance: the authenticated account gate,
building inventory, lease conflict prevention, the repair queue, correct meter
values and billing replay, audit investigation, and reliable notification
delivery. These cover the implemented M1-M7 workflows. This is a design-based
selection, not a measured production-frequency ranking; no production Query
Store or workload trace was collected. The row numbers identify patterns, not
their relative execution frequency.

| # | Real query and source | Index rationale / boundary |
|---|---|---|
| 1 | Identity account lookup by `ObjectId`; [`CurrentAccount.FindAsync`](../../backend/Shared/BuildingAuthorization.cs) / Microsoft sign-in | Retain unique `IX_Accounts_ObjectId`. Equality resolves one account; another index or contact-data copy adds no value. Enabled/deleted-person checks still apply; local account-ID lookup uses the existing PK. |
| 2 | Authorized building inventory ordered by unit number; [`PropertiesController.Units`](../../backend/Modules/Properties/PropertiesController.cs) | Retain unique `IX_Units_BuildingId_Number`. Building equality supplies the leading key; number order/uniqueness already exist. `DeletedAt` remains an explicit residual predicate, not a global authorization filter. |
| 3 | Unit lease overlap/history by date; [`LeaseRules`](../../backend/Modules/Occupancy/LeaseRules.cs), [`OccupancyController`](../../backend/Modules/Occupancy/OccupancyController.cs), and the [unit detail lookup](../../backend/Modules/Properties/UnitDetailsController.cs) | Retain `IX_Leases_UnitId_From_Until`. Unit equality narrows the interval search; the second date bound remains residual. The M3-05 lookup also uses the existing unique lease link on Occupancies and indexed household/unit links on Members and Ownerships. No new index or write cost is introduced; query-plan evidence for the existing lease check does not establish performance of the new person projection. The index does not enforce non-overlap: the existing PK lock and transaction do. |
| 4 | Building/status work queue; [`WorkOrdersController.List`](../../backend/Modules/Maintenance/WorkOrdersController.cs) | Retain `IX_WorkOrders_BuildingId_Status_CreatedAt`. Equality prefixes support the filtered queue. Optional filters, multi-status results and additional sort keys can still require residual filtering/sorting; no universal covering claim. |
| 5 | Exact/range meter readings; [`BillingController`](../../backend/Modules/Billing/BillingController.cs) and [`MeterReadQueries`](../../backend/Modules/Billing/MeterReadQueries.cs) | Retain unique `IX_Readings_MeterId_Date`. Equality plus a date/range supplies billing boundaries and uniqueness. Value retrieval may still use the clustered key. |
| 6 | Latest correction for each reading; [`MeterReadQueries`](../../backend/Modules/Billing/MeterReadQueries.cs) | Retain unique `IX_ReadingCorrections_ReadingId_Sequence`. A backward sequence traversal finds the latest correction without a duplicate descending index. |
| 7 | Retry/replay lookup by exact building, From and Until; [`BillingController.Issue`](../../backend/Modules/Billing/BillingController.cs) | Retain unique `IX_BillingRuns_BuildingId_From_Until`. Equality on all three keys finds an already-issued period and prevents duplicate issuance. The separate `IX_Statements_BillingRunId_UnitId` write constraint remains unchanged; statement detail/history reads are not claimed optimized by this pattern. |
| 8 | Building audit UTC range; [`CommunicationsController.Audit`](../../backend/Modules/Communications/CommunicationsController.cs) | Retain `IX_Audit_BuildingId_At`. Building equality plus time range is supported. Global audit, substring filters and mixed timestamp/ID ordering are not claimed optimized by this index. |
| 9 | Recipient inbox, newest first with ID tie-break, plus unread count; [`CommunicationsController.Notifications` / `UnreadNotificationCount`](../../backend/Modules/Communications/CommunicationsController.cs) | Measure account equality and `(At DESC, Id ASC)` pagination. Cover the existing bounded Notification payload; keep recipient checks and independent count semantics unchanged. Read-flag changes will maintain included values. |
| 10 | Pending outbox batch ordered by creation time; [`ScheduledOperations.ExecuteAsync`](../../backend/Shared/ScheduledOperations.cs) | Measure `DeliveredAt IS NULL`, `ORDER BY CreatedAt`, `TOP(500)`. A filtered ordered covering index can exclude delivered history and avoid sorting/lookup; retained unique `IX_Outbox_Key` still owns deduplication. Delivery removes a row from the filtered index, not from retained history. |

All ten index definitions are in
[`OperationsDbContext.OnModelCreating`](../../backend/Shared/OperationsDbContext.cs).
Eight patterns retain an existing appropriate index; two replace a narrower
index. DB-C05 requires justified indexes for ten patterns, not ten new indexes.

## Implemented physical indexes

`20261222122228_NotificationQueueIndexes` replaces exactly two nonunique
indexes; it creates no table, column, relationship, unique key, data backfill,
seed or trigger. The generated snapshot/designer match the EF model.

| Table | Removed index | Replacement keys | Included columns / filter |
|---|---|---|---|
| Notifications | `IX_Notifications_UserAccountId` | `IX_Notifications_UserAccountId_At_Id`: `(UserAccountId ASC, At DESC, Id ASC)` | INCLUDE `Kind, ResourceId, Read, Version`; unfiltered |
| Outbox | `IX_Outbox_DeliveredAt` | `IX_Outbox_CreatedAt_Id`: `(CreatedAt ASC, Id ASC)` | INCLUDE `Key, Kind, ResourceId, RecipientId, DeliveredAt, Version`; WHERE `DeliveredAt IS NULL` |

The inbox's recipient prefix still supports its FK and per-recipient count.
Including `Read` avoids a second new index solely for unread count, but counting
still examines the recipient's entries; no constant-time-count claim is made.
The outbox includes its nullable filter column and the current entity projection.
There is no production index hint. `IX_Outbox_Key` and both clustered PKs remain.
An ordered scan of 600 pending index entries is not a scan of 60,000 history rows.

The worker still orders only by CreatedAt. Ties among pending messages were
unspecified before and remain unspecified; the physical ID suffix is not a new
FIFO tie-break API promise. The inbox retains its explicit ascending ID tie-break.
No endpoint, filter, page-size/error contract, response shape, client artifact,
authorization predicate, retry rule or transaction/lock boundary changes.
ARC-08 was assessed: no no-op OpenAPI/API-convention edits are necessary.

## Paired actual execution plans

Captured **2026-12-22 12:29:50 UTC**, SQL Server **16.0.4325.4**, compatibility
level **160**. The baseline is the complete Preview migration chain through
`UnitArchivalAndFixedLayoutSizes`; the after state adds only this migration.
Both states use the same disposable database and complete row values, including
rowversions. The fixture has 40,000 notifications (20,000 for the selected
recipient, with tied timestamps) and 60,000 outbox rows (600 pending).
Statistics are explicitly updated with FULLSCAN before the comparison.

Capture executes `query.CreateDbCommand()` with EF's real parameter values and
types, enabling `STATISTICS XML` and `STATISTICS IO` on the same connection.
It consumes both the result rows and the actual-plan result set; the plans
contain runtime counters, not just estimated plans. The readable `.sql` scripts
use `ToQueryString()` declarations for manual replay; those declarations were
not substituted for production parameters during plan capture.
There are no forced indexes, synthetic optimizer hints, shared cache resets,
uncommitted-read hints or timing gates.

| Query / result | Before logical reads | After logical reads | Actual access path before -> after | Optimizer subtree cost before -> after |
|---|---:|---:|---|---|
| Inbox, page 1 / 25 rows | 621 | 3 (99.5% fewer) | Clustered scan + Sort -> recipient Index Seek, no Sort | 1.84501 -> 0.00354846 |
| Pending outbox / 500 rows | 1,205 | 16 (98.7% fewer) | Clustered scan + Sort -> ordered filtered Index Scan, no Sort | 1.00332 -> 0.003972 |

Optimizer costs are estimates in optimizer units, **not elapsed seconds**.
Logical reads count cached page accesses, not disk reads or end-user latency.
These are controlled local measurements, not a production SLA or evidence that
every query shape benefits.

Paired files, suitable for opening in an actual-plan viewer:

- Inbox: [before](evidence/db-c05/inbox-before.sqlplan),
  [after](evidence/db-c05/inbox-after.sqlplan),
  [generated SQL](evidence/db-c05/inbox.sql).
- Pending outbox: [before](evidence/db-c05/outbox-before.sqlplan),
  [after](evidence/db-c05/outbox-after.sqlplan),
  [generated SQL](evidence/db-c05/outbox.sql).
- [Measurement manifest](evidence/db-c05/measurements.json): exact migrations,
  fixture sizes, returned-row counts, IO messages, operators, optimizer costs
  and before/after index row/page counts.

All artifacts contain synthetic identifiers only. No retained application
database, secret, credential, real resident data or connection string was used
or exported. Only the two measured patterns have paired plan/performance proof;
the other eight are source/index rationale, not invented benchmark results.

## Storage, writes and rollout

In this fixture the inbox replacement uses **542 vs 263** 8-KiB pages
(+279 pages), trading space and included-value maintenance for ordered covered
reads. The pending-outbox replacement uses **34 vs 346** pages (-312 pages)
and contains **600 vs 60,000** rows. These allocation counts are observations
after fixture insertion/index build, not a fragmentation target or capacity
forecast.

Read/unread changes maintain the inbox's included Read/Version values. New
inbox/outbox inserts maintain their indexes; delivery removes the corresponding
filtered-index entry while retaining its outbox row and deduplication key.
A larger pending backlog or longer event keys changes size/cost. Measure live
distribution and writes before making broader capacity or fill-factor changes;
no unsupported fragmentation/rebuild schedule or automatic index management
is introduced.

Use the existing separate migration principal and reviewed deployment process.
Ordinary CREATE/DROP INDEX may take schema locks and requires space/log capacity;
there is no online/zero-downtime guarantee. Plan an appropriate maintenance
window and recovery path with the database owner. The migration is transactional,
contains no business-data writes, and Down recreates the two predecessor indexes
without deleting rows or changing rowversions. Repeated application remains
governed by EF migration history. The hosted approved-batch boundary is **not**
expanded by this change; deployment approval remains a separate gate.

## Reproduction and verification

From the repository root with its existing Rancher/Docker prerequisites:

```powershell
.\scripts\Test-Backend.ps1 -KeepResults -CaptureIndexEvidence -Filter 'FullyQualifiedName~IndexTuningTests'
```

The runner creates a uniquely named SQL container/network; each test owns a
strictly prefixed disposable database. It never uses the retained app's SQL
container/database. Evidence export is opt-in and writes generated files to
`artifacts\index-tuning`; ordinary test runs do not rewrite checked-in evidence.
Compare any rerun's actual manifest rather than replacing these figures by hand.
SQL version, statistics, distribution and optimizer choices can vary.

The two new SQL tests verify:

- Exact key order, ASC/DESC directions, INCLUDE lists and filtered predicate;
  replacement of the redundant predecessor indexes and retention of unique Key.
- Identical ordered query results and complete notification/outbox row values
  through upgrade, downgrade and re-upgrade; current model/snapshot agreement.
- Empty results, tied inbox dates across pages, another recipient's records,
  end-of-history empty pages and the 500-message pending limit.
- Mark-all-read, unread count, individual unread reversal, automatic rowversion
  changes, delivered-row exclusion and re-entry into the pending index.
- Maximum-length notification Kind/outbox Key/Kind values, preserved duplicate-key
  rejection and notification-account FK rejection.

| Command | Result |
|---|---|
| Focused index command above | PASS: 2/2 real-SQL tests; four actual plans and manifest captured |
| `.\scripts\Test-MigrationPolicy.ps1 -BaseRef origin/preview` | PASS: 24 versioned migrations; integrated migration source unchanged |
| `.\scripts\Test-MigrationPolicy.Tests.ps1` | PASS: 9 policy regression cases |
| `node --test scripts/api-conventions.test.mjs` | PASS: 41/41 checker regression tests |
| `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md` | PASS: unchanged contract; 131 operations and 39 pre-existing metadata gaps remain visible |
| `dotnet format whitespace` on the changed backend/test C# files, with `--verify-no-changes --no-restore --include` | PASS: model, snapshot, new migration/designer and index tests; workspace-loading warnings emitted; no integrated migration reformatted |
| PowerShell parser on `scripts\Test-Backend.ps1`; new migration encoding check | PASS: valid syntax; UTF-8 without BOM and LF |
| `.\scripts\Test-Backend.ps1 -KeepResults` | PASS: 492/492 tests, 0 failed; full SQL-backed run completed successfully |

Human review/acceptance, successful remote CI and hosted rollout are not claimed.

## Requirement validation (2026-12-22)

The supplied requirement is: "Indexes for the ten most important query patterns,
each justified, with before-and-after execution plans for at least two of them."
Its evidence artifact is an "Indexing note with plans."

| Criterion | Verified evidence | Local result |
|---|---|---|
| Ten important query patterns, each justified | Ten numbered, source-linked patterns above; each has the matching existing/replacement index and a stated rationale/boundary; selection basis is explicit | Met |
| Paired execution plans for at least two | Four parseable actual XML plans for patterns 9 and 10; runtime counters, returned rows and operators independently cross-checked against the manifest; no forced indexes | Met |
| Indexing note with plans | This note links both plan pairs, both generated SQL scripts and the measurement manifest, and records write/storage/rollout trade-offs | Met |

Focused SQL test results were read back from
`artifacts\tests\_67eaff7471b6_2026-12-22_12_29_51_net10.0.trx`:
2 executed, 2 passed, 0 failed. Both target branches were refreshed again
during this validation and still match the revisions recorded above.
The full backend run subsequently passed: 492 executed, 492 passed, 0 failed,
recorded in `artifacts\tests\_574c9545bf49_2026-12-22_12_32_41_net10.0.trx`.
The requirement evidence is locally complete; this does not authorize task
closure or rollout.

The SQL architecture review compared model/migration/snapshot definitions with
the dictionary, M6 access-pattern table, database ADR, migration guidance,
transaction/pooling boundaries and storage/worker threat assessment.
The two index definitions and plan links are current; unchanged ERD relationships
and transaction/pooling protocols are explicitly explained rather than redrawn.
`AGENTS.md` and `.github/copilot-instructions.md` now explicitly require this
documentation-to-code comparison, including affected index rationale/plan
maintenance, before future commits or PRs.
