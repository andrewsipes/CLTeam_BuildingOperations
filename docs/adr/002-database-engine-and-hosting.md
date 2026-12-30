# ADR 002: SQL Server and local Rancher Compose hosting

> M3-08 (2026-12-29): private SQL holds one immutable, size-limited original
> PDF per effective lease. A separate binary row keeps blobs out of lease
> lists, and the existing initializer applies the additive migration.
> No new store or deployment authority, and this ADR remains Proposed.

- Status: Proposed for review; records the existing implementation
- Requirement: [DB-C01 (#108)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/108)
- Scope: Local development, testing, and project demonstrations; not production hosting
- Inspected baseline: `preview` at `c12ff00300ce3c56efced5abefd22f782ef5cace`

## Context

### M5-02 optional photo amendment (2026-12-23; proposed status unchanged)

Store one bounded optional photo as nullable Reading binary/media-type columns
inside the existing SQL storage and atomic reading transaction, following the
current maintenance-photo storage boundary. No separate upload service, blob
provider or codec dependency is added. Lists project media type without bytes;
an authorized attachment endpoint fetches by exact reading/meter identity.
Existing append-only guards apply; a SQL CHECK enforces paired metadata and
size, and downgrade refuses to discard recorded photos. Relationships, index
keys, locks and pooling remain unchanged. Increased database/backup size and
the absence of re-encoding/EXIF stripping remain explicit SEC-07 residual risks.

### Selected M5 finance extension (2026-12-22; proposed status unchanged)

Retain SQL Server, EF, one issuance transaction and append-only financial
history. Building payment terms and a run retry fingerprint are bounded scalar
metadata. Corrections belong in a separate normalized StatementAdjustments
relation with restrictive statement/account FKs, signed amount, reason and
actor-scoped retry key, not edits to statement totals or serialized arrays.
Payments retain nullable historical date/method/reference; new APIs require
actual manager input or injected fake-provider values. No external payment
service or new dependency is introduced.

Reconciliation independently aggregates payments/adjustments, preserving
household attribution and avoiding join multiplication. Shared actor-then-
statement locking serializes retries, payments and credits; overdue workers
use the same statement guard and adjusted balance. Cross-row nonnegative
charges/overpayment remain application invariants, not SQL CHECK claims.
Existing history triggers, outbox commit and post-commit cache invalidation
remain. Nullable history is never backfilled with guessed dates. Guarded
downgrades refuse to discard recorded terms, fingerprints or receipts.
Schema locks, rollout review and direct-privileged-SQL residual risks remain
database-owner responsibilities. This does not accept this ADR or authorize
deployment, refunds or running migrations on the retained application.

### M5-01 explicit meter details (2026-12-22; proposed status unchanged)

M5-02 keeps readings relational and append-only, adding nullable historical
period metadata and a filtered unique meter/period index instead of a separate
period service/table. New submissions require explicit bounds; no legacy period
is inferred. The existing building lock also protects differently bounded
overlap checks. Dates and derived closing windows are not copied into a mutable
cache. Existing transaction and hosting boundaries remain unchanged.

Keep the existing Meter relation, scoped access and SQL building/unit locks.
The additive `MeterDetails` migration stores nullable installation and measure
details for unknown historical meters, with a paired-value/date-order CHECK.
New API creation requires actual values. No creation-time or deployment-time
backfill is asserted to be an installation date. Existing reading-date and
meter-serial indexes still serve the same queries; no new index or table is
needed. Default catalog additions preserve matching administrator-owned entries.
Down refuses to discard populated details. This changes neither hosting nor
the proposed status of this ADR, and authorizes no hosted migration.

### DB-C06 programmable reconciliation (2026-12-22; proposed status unchanged)

Keep authorized business writes and billing calculations in the backend.
Add a nonmaterialized balance view and two inline table-valued functions for
read-only SQL reconciliation, reusing the existing hybrid payment audit trigger
rather than duplicating captures. No new store, EF model/table/column/index,
runtime grant, API route or hosted migration authorization is introduced.
Functions use explicit building/date parameters, not caller authorization or
historical as-of accounting. Real-SQL tests cover precise aggregation, retained
history, scope, trigger rollback and repeatable Up/Down/idempotent deployment.
See the [object contract](../architecture/programmable-data-objects.md).
This amendment does not accept this ADR or complete broader M5/M7/DB-C09 work.

### DB-C05 measured index replacement (2026-12-22; proposed status unchanged)

Keep SQL Server/EF and the existing normalized/transactional outbox design.
The [ten-pattern indexing note](../architecture/index-tuning.md) supplies paired
actual local SQL plans for two physical index replacements: recipient/time/ID
covering inbox access and a pending-only creation-time/ID covering outbox index.
Unique keys, PK/FK/checks, issued-history protections and pinned PK locks do not
change. No new store, external dependency, message transport or authorization
path is introduced. Covered read-state values cost additional index maintenance;
pending-only storage excludes delivered rows without deleting their history.
Full-row migration round-trip tests and existing domain regressions protect the
boundary. Schema-lock/space planning and separate hosted migration approval
remain database-owner responsibilities. This does not accept this ADR or certify
production workload performance.

### M2-04 reversible unit removal (2026-12-21; proposed status unchanged)

The additive UnitArchivalAndFixedLayoutSizes migration retains each Unit ID
and its history, adding nullable DeletedAt instead of cascading removal.
Active access paths filter it explicitly; authorized history joins retain it.
Archive and restore use the existing SQL transaction, building/unit locks,
rowversion, audit and post-commit cache invalidation. New operational writes
share the unit lock to prevent a removal race. A fixed-size feature constraint
and preflighted geometry normalization apply existing 90 by 80 core defaults.
Expansion collisions abort migration; downgrade refuses while archived rows
exist, rather than silently making them active. This does not approve hosted
migration execution, change database/hosting technology, or authorize reseeding.

### M1-03 model extension (2026-12-14; proposed status unchanged)

Required email/phone live only on People, preserving the existing optional
one-to-one account and separate additive role relations. Contact values are
not unique login identifiers: households may share them. SQL enforces NOT NULL,
length and non-space checks; MVC validates email/phone syntax. Person edits
use their own rowversion and redact contact values from audit changes.
The additive `PersonContacts` migration backfills this demonstration project's
synthetic old rows without changing IDs or access grants. No new service,
storage engine, authentication flow or embedding strategy is introduced.
See the [updated model](../architecture/data-model.md), [dictionary](../architecture/data-dictionary.md)
and [migration/seed boundary](../architecture/migrations-and-seed.md#m1-03-required-person-contacts-2026-12-14).

Building Operations stores related buildings, units, people, household
memberships, leases, meters, readings, tariffs, billing runs, statements, and
payments. A statement must remain attributable to the household that was billed,
even after a move-out. Conflicting lease writes must not reserve the same unit
for overlapping dates, and shared charges must reconcile to the cent.

The team confirmed general SQL familiarity and a preference for the Microsoft
ecosystem. The repository already uses C#, EF Core's SQL Server provider,
T-SQL migrations, and real-SQL integration tests. Retaining those tools builds
on the project's existing experience; this is not a claim that every member
has production database administration expertise.

SQL is not mandated, and PostgreSQL is an example rather than a requirement.
The choice must fit these invariants and access patterns, not just vendor
preference. No measured workload currently justifies paying the complexity
cost of a distributed, partitioned financial system.

## Decision

**M2-02 extension (2026-12-15):** keep derived occupancy and repair states
as live relational projections. Persist only nullable, bounded
`Units.UnavailableReason` for the manager-owned manual marker; null is
available, avoiding a redundant boolean and inconsistent state combinations.
The additive migration changes no FK/index or hosting boundary. SQL rejects
space-only reasons; the API additionally rejects all whitespace, enforces
manager scope and uses Unit rowversion. The field is audit-redacted and
excluded from shared geometry. This ADR remains **Proposed**.

**M3-02 update (2026-12-14):** retain the existing normalized Ownerships
unit/person/date relation and SQL date-order constraint. Do not introduce an
optional share field or a new store. Effective ownership now participates in
resident-unit access alongside existing household/lease relationships, with the
same building-scoped Resident role. This is an application authorization-query
change, not a migration or a change to the Proposed status of this ADR.

**M2-01 extension (2026-12-13):** retain the same SQL store and property
aggregate. Add bounded building contact/status strings and nullable
unit type/room-count columns with SQL domain checks. Common areas remain Units
with `IsCommonSpace`, not a second store/table. Null unit attributes preserve
unknown legacy history; the new UI requires explicit values for individually
managed units, including commercial, storage and parking. Building status does
not copy the derived occupancy/repair state. Following the engineer's same-day
clarification, use a `BuildingStatus` enum stored as Active/Inactive strings,
a two-choice dropdown and matching API/SQL validation. A subsequent migration
preserves the original migration and requires explicit classification of unknown
legacy statuses; only the positively identified v2 synthetic fixture is updated.
No historical unit data is synthesized.
See the [M2 spec](../specs/m2-properties-and-floor-maps.md) and updated
[model/dictionary](../architecture/data-model.md). No hosting, service or
authorization boundary changes. This ADR remains **Proposed**.

**DB-C04 update (2026-12-10):** initialization and runtime credentials are now
separate. The Compose `migrate` service applies EF migrations and provisions a
limited SQL login before API startup; the API no longer runs migrations as `sa`.
This supersedes historical startup/credential descriptions below, not the
engine, model, or hosting decision. See
[Proposed ADR 009](009-controlled-database-initialization.md) and the
[migration/seed runbook](../architecture/migrations-and-seed.md).

Retain **Microsoft SQL Server 2022 with Entity Framework Core**, hosted as the
**`sql` Linux container in Docker Compose on Rancher Desktop's dockerd (moby)
engine** for local development and demonstrations. Tests use an isolated SQL
Server container instead of the application's database.

Keep one relational `BuildingOperations` database shared by the backend modules.
The ASP.NET Core API owns database access, authorization, and domain validation;
the Next.js frontend never connects to SQL directly. This ADR formalizes the
working design rather than introducing a database migration or another datastore.

The selected hosting scope was explicitly confirmed as local/demo. It does not
select, provision, or certify a production deployment.

## Options considered

| Option | Consistency and query fit | Team and hosting trade-off | Outcome |
| --- | --- | --- | --- |
| SQL Server 2022 + EF Core, local Rancher Compose | Transactions, foreign keys, exact decimal storage, joins, and the existing locking strategy fit related operational and financial records. | Matches the team's Microsoft preference/general SQL familiarity and existing provider, migrations, tests, and launcher. We own the single host and database operations. | Selected for the confirmed local/demo scope. |
| PostgreSQL with an EF Core provider, local container | Also a suitable relational choice for transactions, joins, reference integrity, and exact numeric calculations. | Could meet DB-C01, but would require replacing the provider, migrations, SQL Server lock hints, `rowversion` handling, triggers, and SQL-specific backup tests. No team PostgreSQL advantage was supplied to justify that work. | Valid alternative, not a reason to migrate an already working implementation. |
| Azure Cosmos DB for NoSQL, managed cloud service | Document aggregates can work, but the current model depends on cross-record relationships and building-wide billing. Transaction boundaries and reference enforcement would need redesign. | Introduces partitioning, conditional writes, denormalized read models, cloud configuration, and a new test/tooling path rather than reusing the team's SQL foundation. | Not selected; correctness is possible, but requires the additional design below. |
| Azure SQL Database, managed cloud hosting | A relational hosting alternative that could retain much of the application model, subject to compatibility verification. | Adds remote connectivity, cloud access, and service costs to a project explicitly hosted locally. Managed hosting would reduce some operator duties, but is not the selected demonstration environment. | Reconsider for a separately scoped production deployment, not provisioned here. |

### Expected access patterns

| Pattern | Why the relational model fits |
| --- | --- |
| Units, people, households, and lease history | Joins and date predicates relate people to the correct unit/household interval without maintaining duplicate resident lists. The lease index starts with `UnitId` and includes its date boundaries. |
| Billing a whole building for a bounded period | Query residential units, covering leases, boundary readings, and effective tariffs together; commit all issued statements and their lines in one database transaction. |
| Resident statements and balances | Authorize household history, retrieve issued lines, and sum related payments without copying a mutable balance into several documents. |
| Repairs, audit, and staff lists | Building/status/time filters, ordering, pagination, and aggregates fit SQL queries. Existing indexes include work-order building/status/creation time and audit building/time. |
| Background notifications | Keep business changes, audit entries, and outbox records in the same commit, then deliver retry-safe in-app notifications. |

Correct authoritative writes take priority over accepting conflicting writes
during database unavailability. Billing does not rely on cached dashboard
aggregates. This does not mean every read runs at serializable isolation:
ordinary lists can change between requests, while issuance uses the stronger
transaction and lock boundaries described below.

## How the current implementation enforces correctness

**BE-C06 update (2026-12-08):** See the
[transaction and connection-pooling note](../architecture/sql-transactions-and-pooling.md)
for the shared explicit write boundary, effective driver defaults, and
rollback verification. The engine and hosting decision is unchanged.

**BE-C08 update (2026-12-22; Proposed status unchanged):** retain the
API-hosted timer and transaction-owned jobs lock, rather than introducing a
scheduler dependency or job-history table. Share the payment statement guard
with overdue marking and recheck balance after acquiring it. Bound reminder
discovery to 100 pending leases and identify auto-close events by resolution.
Expose per-job outcomes under five stable requirement/name pairs with shared
run ID/batch UTC times; log committed counts only after commit. Failure and
cancellation records do not claim independent stage commits or known counts.
Retain the existing instance-local health and independent failure audit. Central log
retention, per-recipient backpressure and durable cluster-wide execution
history remain operational/design follow-ups, not guarantees of this change.
The [job spec](../specs/be-c08-scheduled-jobs.md) records real-SQL rerun,
contention, boundary and recovery evidence. No model/schema/ERD change.

| Invariant | Implemented mechanism and source |
| --- | --- |
| Related records exist and history is retained | [OperationsDbContext](../../backend/Shared/OperationsDbContext.cs) defines foreign keys with restricted deletion, date/value checks, and unique keys. [Entities](../../backend/Shared/Entities.cs) use SQL `rowversion` through `[Timestamp]` to detect stale edits. Resource authorization remains in the backend. |
| No overlapping non-cancelled leases | [LeaseRules](../../backend/Modules/Occupancy/LeaseRules.cs) locks the unit row with `UPDLOCK, HOLDLOCK` inside the caller's transaction, including when no lease exists yet. It rejects `existing.From < requested.Until && existing.Until > requested.From`. Dates are half-open `[From, Until)`, so adjacent leases are allowed. [Lease creation/amendment](../../backend/Modules/Occupancy/OccupancyController.cs), [resident move-in](../../backend/Modules/Occupancy/ResidentsController.cs), and [draft activation](../../backend/Modules/Occupancy/LeaseDraftsController.cs) use this shared rule. Drafts are stored separately; a draft is consumed only when the effective lease commits. |
| Exact financial calculation | [BillingCalculator](../../backend/Modules/Billing/BillingCalculator.cs) uses C# `decimal`, rounds money to two places away from zero, prorates rent by actual calendar days, and uses largest-remainder allocation with stable GUID tie-breaking. Shared allocations sum to the original charge. SQL decimal properties use precision 18, scale 4; final money values are rounded before storage. |
| Consistent, all-or-nothing billing issuance | [BillingController](../../backend/Modules/Billing/BillingController.cs) uses a serializable transaction and a building-row update/hold lock. It requires exactly one non-cancelled lease covering the entire period for each residential unit, exact boundary readings, and an applicable tariff without a mid-period change. Issuance saves the run, statements, lines, audit, and outbox together. |
| Retry-safe financial writes | Unique building/from/until and run/unit keys back issuance. Identical issuance replays return the original run; changed inputs and overlapping issued periods conflict. Optional submitted preview fingerprints reject a changed calculation. Payments lock the account and statement, use a unique actor/idempotency key, and reject overpayment. Payments are simulated, not a bank integration. |
| Issued history cannot be silently rewritten | EF guards and the [immutable-history migration](../../backend/Migrations/ImmutableHistory.cs) protect issued financial records and other append-only history. Statement financial content cannot change; its overdue flag can. Lease/member edits affecting issued history are also rejected by the occupancy API. |

Foreign keys and a lease date index alone do **not** prevent interval overlaps.
Draft creation and unit reclassification also take the unit lock. This
keeps the residential-unit requirement stable while a draft is added or
promoted; no new database-wide isolation or exclusion constraint is implied.

Lease terms are nullable columns on drafts and effective leases. Activation
copies them under the existing transaction. No existing amount is assigned
a currency, and no deposit or note is copied into financial history.
Optional predecessor FKs preserve renewal lineage. Draft cancellation and
activation use the same unit lock; lease termination takes the billing-building
lock before the unit lock and uses the existing effective end field.
Scheduled ending uses the existing jobs lock and unit guard to record a
nullable UTC timestamp without rewriting lease or financial dates.

That guarantee depends on every lease writer following the shared transactional
locking protocol. Likewise, triggers protect changes to existing history, not
the correctness of arbitrary inserted charges. Direct SQL writers must not
bypass the application's validation/transaction paths; a database owner can
also bypass database protections. SQL is the foundation, not a substitute for
tested domain rules.

**DB-C03 follow-up (2026-12-09):** strengthens the SQL implementation with composite ancestor-scope FKs,
closed integer-enum CHECKs and an explicit transaction precondition on the shared
unit guard, rejecting dirty-read/snapshot isolation. Lease and occupancy writers
pin the same primary-key index so covering indexes cannot split the lock boundary.
The [integrity evidence](../architecture/data-integrity.md) documents the
migration, controlled contention tests and validation commands. This follow-up
does not change this ADR's Proposed status or introduce a different lease story.

### What a NoSQL choice would require instead

Cosmos DB is not inherently incapable of enforcing these rules. An alternative
design would need to:

1. Co-locate each building's invariant-related unit, lease, reading, tariff,
   billing, statement, and outbox documents in one logical partition/container.
   The documented transaction boundary is a logical partition, not the entire
   account.
2. Check lease intervals and update a shared unit guard in the same transaction
   as the lease write. Conditional versions/write conflicts on that guard must
   serialize concurrent reservations, including an initially empty lease range;
   a separate query followed by an unconditional insert is insufficient.
3. Use a building guard and a transactionally validated billing snapshot, with
   deterministic period/statement identifiers for idempotency. Validate
   referenced units and households explicitly and preserve issued ownership
   snapshots instead of relying on foreign keys. Restrict destructive reference
   changes in every writer.
4. Preserve exact decimal calculation in the backend. Store rounded money as
   integer cents, and readings/rates with explicit fixed scales; do not use
   JavaScript floating-point arithmetic for financial reconciliation. Commit
   statement lines, totals, audit, and outbox atomically.
5. Design authorized read models for people/lease history, balances, and
   cross-building reports rather than assuming relational joins. Test
   concurrency, read freshness, partition growth, transaction limits, and
   cross-partition account/reference workflows. Do not silently replace atomic
   billing with eventual consistency when a building exceeds those limits.

This would be a new persistence architecture, not a provider swap. Strong read
consistency alone would not create cross-partition transactions or foreign keys.
The additional implementation and operating burden is not justified by the
current access patterns or confirmed team familiarity.

## Hosting, operations, and consequences

**HTTP and TLS termination update (2026-12-10):** The local Compose API now
listens on HTTP at `backend:8080`; its direct host binding is restricted to
loopback. The frontend proxy uses `BACKEND_BASE_URL`, with Compose configured
for the service address and host-run development defaulting to
`http://localhost:8080`. The intended PaaS boundary terminates public TLS before
traffic reaches the application containers. This records the requested
transport arrangement; it does not select a PaaS provider or establish a
production hosting decision. Secure cookies and antiforgery remain enabled.
This changes no SQL engine, persistence, schema, or access pattern, so the data
model and dictionary are unaffected. ADR status remains Proposed.

**Local login follow-up (2026-12-11):** The
[local Compose path](../specs/ops-c04-deployment-and-bootstrap.md#certificate-free-local-login-2026-12-11)
no longer uses service TLS or certificates. Separate App Services can still
communicate over public HTTPS by setting `BACKEND_BASE_URL`; each edge
terminates TLS before the request reaches its container. The backend
processes only the original scheme from explicitly configured immediate
proxy IPs. Validate this trust boundary in the actual deployment; do not
assume a universal App Service proxy IP range.

**App Service HTTPS ingress follow-up (2026-12-16):** This supersedes the
December 11 static proxy IP guidance for App Service, not the local Compose
transport. For hosted Entra applications, the backend can explicitly rely on
verified App Service HTTPS Only ingress and does not trust forwarding
headers. Follow the [slot configuration and upgrade order](../../frontend/README.md#frontend-https-and-cookie-sessions)
and verify that application traffic cannot reach the container directly.
This does not change the database decision or the ADR's Proposed status.

**SEC-06 transport policy follow-up:** The public frontend opts into HSTS
under the same verified ingress assumption. HTTPS backend responses also
carry HSTS outside Development. HSTS is host-only and does not replace
HTTPS Only or prove the edge settings. See the [hosted acceptance checks](../operations/app-service-delivery.md#sec-06-transport-and-header-checks).

### Local browser transport update (2026-12-09; superseded by the update above)

At this revision, the default local Compose frontend served the browser over
HTTP at `http://localhost:8090`, while the API proxy used HTTPS to the backend.
The December 10 update above supersedes that backend transport. The local
frontend HTTP entry point remains; use the December 11 update for the current
local cookie and TLS setup. This does not mark the ADR's decision accepted.

- [Base Compose](../../docker-compose.yaml) uses
  `mcr.microsoft.com/mssql/server:2022-latest`, mounts the `operations-sql`
  named volume at `/var/opt/mssql`, and publishes no SQL host port. Only the
  backend is configured with the database connection string. The
  [published-image overlay](../../docker-compose.release.yaml) changes the
  application images, not the SQL hosting model.
- The [startup guide](../rancher-startup.md) describes the supported launchers.
  Compose waits for SQL health before starting the API, which runs EF
  migrations with `--migrate`. Keep the same project/volume and credentials
  across restarts. A persistent volume survives container replacement; it is
  **not a backup** and does not protect against host or volume loss.
- This keeps development and demonstrations local and uses the existing
  launcher and test tooling without requiring a cloud database subscription.
  It also concentrates failure on one workstation: there is no configured
  database failover or availability guarantee.
- We own SQL image updates, resource capacity, credentials, backups, and recovery.
  `2022-latest` is a moving tag, not a pinned cumulative update; validate image
  updates with the SQL suite. Building/unit locks simplify correctness but can
  cause contention. Revisit indexing and transaction scope based on measured
  load rather than introducing sharding speculatively.
- The backup/restore integration test exercises SQL backup with checksums,
  restore to a separate disposable database, restored data, and an audit
  trigger. It does not establish a scheduled, off-host backup service,
  retention policy, or measured recovery-time/recovery-point objectives.
- The local connection uses `sa` and `TrustServerCertificate=true`; these are
  not production security settings. A production decision must address a
  least-privilege runtime principal separate from migrations, validated TLS,
  secret management, appropriate SQL licensing, capacity, backup retention,
  restore drills, and availability/recovery targets. Developer edition is
  licensed for non-production use; do not infer production rights from the
  availability of the container image.
- SQL Server-specific locking, migrations, triggers, and concurrency tokens
  intentionally reduce portability. Reconsider the engine/host if production
  operating costs, team expertise, required availability, or measured workload
  change; rerun invariant/concurrency tests before accepting a replacement.

## Verification and DB-C01 coverage

This change adds a decision record, not runtime behavior. The mechanisms above
were checked against the linked source at the inspected baseline. Existing
checks that a reviewer can run are:

| Evidence | Existing test |
| --- | --- |
| Concurrent reservations have exactly one winner | `ApiTests.ConcurrentLeasesAllowExactlyOneWinner` |
| Shared charges conserve cents, including very small weighted totals | `DomainTests.AllocationPreservesEveryCentAndUsesStableTieBreaking`, `WeightedAllocationHandlesSmallTotals` |
| Rent uses calendar-day proration | `DomainTests.RentIsProratedAcrossCalendarMonthsWithoutDoubleCharging` |
| Preview changes are rejected without saving statements | `ApiTests.BillingIssueRejectsAChangedPreviewWithoutSavingStatements` |
| Issuance/payment retries do not duplicate or overpay | `ApiTests.BillingPreviewIssueAndConcurrentPaymentAreRetrySafe` |
| Immutable history rejects raw SQL edits | `ApiTests.AuditAndIssuedRecordsCannotBeModifiedEvenWithRawSql` |
| Backup can be restored with data and an audit protection | `ApiTests.DatabaseBackupRestoresOperationalDataAndAuditProtections` |

The tests live in [ApiTests](../../backend.Tests/ApiTests.cs) and
[DomainTests](../../backend.Tests/DomainTests.cs). Run
`.\scripts\Test-Backend.ps1 -KeepResults` from the repository root with Rancher
Desktop running. The runner uses disposable SQL resources, not the deployed
application database. Listing these tests is not a claim they were rerun for
this documentation-only change.

| DB-C01 acceptance point | Where addressed |
| --- | --- |
| Compare SQL and NoSQL options | Options considered; concrete Cosmos DB alternative design |
| Select an engine and hosting | Decision; SQL Server 2022 on local Rancher Compose |
| Explain consistency and invariants | Implemented mechanisms and their enforcement boundaries |
| Explain expected query patterns | Access-pattern table |
| Account for team skills | Confirmed general SQL familiarity, Microsoft preference, and existing project tooling |
| Explain trade-offs | Migration/partitioning cost, portability, locking contention, and local hosting/operations limits |

### Public reference checks

The following Microsoft pages were fetched and read while preparing this ADR.
They support the relevant product boundaries, not claims about a deployed cloud
service:

- [Cosmos DB transactions and optimistic concurrency](https://learn.microsoft.com/en-us/azure/cosmos-db/database-transactions-optimistic-concurrency):
  logical-partition transactions and version-based conflict handling.
- [SQL Server on Linux environment variables](https://learn.microsoft.com/en-us/sql/linux/configure/environment-variables?view=sql-server-ver16):
  edition configuration and Developer edition's non-production scope.
