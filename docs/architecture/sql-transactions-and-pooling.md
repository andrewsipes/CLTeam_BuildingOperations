# SQL transactions and connection pooling

Part of [BE-C06 (#102)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/102).
This note supplements [ADR 002](../adr/002-database-engine-and-hosting.md).
The EF Core SQL Server provider and local/demo hosting model are unchanged.

## Transaction ownership

**ARC-02 payment slice (2026-12-28):** the payment action delegates to
`SimulatedPaymentService`; its SQL transaction adapter now owns payment
transaction disposal, the unchanged account-then-statement guards, retry
lookup, separate aggregates and payment/audit/outbox save. The application
commits through that adapter and the existing `Changes.CommitAsync`.
An exact replay or exception disposes without commit; failed lock acquisition
also disposes before propagating. No SQL predicate, access path, isolation,
pooling, cache invalidation or failure-audit boundary changes.
See [Proposed ADR 012](../adr/012-payment-application-boundary.md).

**M5-06/M5-09 (2026-12-22):** adjustments use the same actor-account guard
then statement-row guard as payments. They compare full retry identity and
recompute adjusted charges while locked; payment caps and both overdue checks
include signed adjustments. A later credit can produce a credit owed, not a
refund. Building settings use the existing building guard plus rowversion,
serializing with previews/issuance. Fake-provider receipt creation is local
and occurs after replay and balance checks, inside the existing transaction.
No provider network transaction, new isolation level, pool setting, durable
cache or distributed lock is introduced.

| Workflow | Boundary |
| --- | --- |
| Shared controller writes, including repair transitions and assignment | `Changes.SaveAsync` starts an explicit `ReadCommitted` transaction if there is no active EF transaction. The write, related history, success audit, and outbox records save together. |
| Lease creation, amendment, move-in, draft creation/activation, and unit classification | The controller owns the transaction and uses the same unit-row `UPDLOCK, HOLDLOCK` through commit. Draft creation checks classification but does not reserve dates. Activation re-reads the draft and commits its removal, the effective lease, and the audit event together. Changing classification checks for draft and lease references under the guard. |
| Billing issuance and reading corrections | Issuance uses `Serializable`; it and the reading paths take the building-row lock before changing billing inputs. Financial writes, success audit, and outbox entries commit together. |
| Payments and overdue marking (BE-C08, 2026-12-22) | Payments take the account guard, then the statement guard. The scheduler selects at most 100 candidate statement IDs, takes that same statement-row `UPDLOCK, HOLDLOCK`, and rechecks the unpaid balance before flagging/notifying. Issued financial content and due dates are immutable; `Overdue` remains a historical processing marker, not a live balance. |
| Lease cancellation, renewal, and termination | Draft cancellation and linked renewal use the shared unit lock. Termination and activation with membership continuation take the billing-building lock first. Continuation serializes with membership edits, adds new periods only, and commits them and their audit records with activation. Termination preserves issued periods. |
| Scheduled operations | A transaction-owned SQL application lock serializes runs; state changes and delivery commit together, even when they require multiple saves. Natural lease ending also acquires the unit lock before rechecking the lease and recording its transition. Reminder discovery selects at most 100 distinct leases with missing recipient keys, locks buildings before units, and rechecks eligibility. Recipient fan-out is not capped at 100. |

When a caller owns a transaction, the shared save helper neither starts
another one nor commits it. Callers using that helper commit through
`Changes.CommitAsync`, which marks the request committed for audit and
invalidates the local read cache only after the database commit succeeds.
Disposing an uncommitted transaction rolls back its writes. Rejected
important operations can still write a **separate failure audit** after the
transaction unwinds; see [ADR 007](../adr/007-structured-audit-records.md).
This is not a second success event or proof that business data changed.

**BE-C08 run evidence (2026-12-22):** the existing worker returns committed
operation/delivery counts and writes five named per-job Success records and
a summary after commit, including shared run ID and batch UTC start/end.
Failures produce per-job `BatchFailed` records; shutdown produces `Cancelled`.
Both leave commit confirmation false and counts unknown, rather than claiming
an earlier stage committed or an unexecuted stage ran successfully. Batch
times are not individual job durations. Failed attempts retain the independent
System failure audit; worker health/logging reports failure and a fresh scope
retries at the next tick. No-op runs log zero counts. The existing dashboard
shows instance-local last-start/completion/failure and consecutive failures;
it resets on restart. Log collection/retention is deployment-owned, not a
new durable cluster-wide scheduler ledger.
See [the job contract and test evidence](../specs/be-c08-scheduled-jobs.md).
This BE-C08 amendment does not change the EF model, isolation policy,
database engine, pool settings or API contracts.
For shutdown during an executing SQL command, normalize only when all SqlClient
errors match client-side error 0/class 11/state 0 and the operation token is
cancelled, including duplicated cancellation errors. This preserves outcome reporting without treating
other SQL errors as cancellation or changing transaction ownership.

**DB-C05 (2026-12-22):** the [inbox/outbox index replacements](index-tuning.md)
change physical read access, not these transaction, pinned PK-lock, application-lock
or connection-pool boundaries. Index DDL still needs a reviewed migration window
and space/log capacity; the paired local plans do not establish online rollout
or production pool sizing.

## Effective settings and connection lifecycle

The [API registration](../../backend/Program.cs) uses scoped `AddDbContext`
and reads `ConnectionStrings:Operations`. The bundled
[Compose connection](../../docker-compose.yaml) does not override these
Microsoft.Data.SqlClient defaults:

| Setting | Default | Meaning |
| --- | --- | --- |
| `Pooling` | `true` | Reuse physical SQL connections within an API process. |
| `Min Pool Size` / `Max Pool Size` | `0` / `100` | Bounds apply per pool, not per server or across replicas. |
| `Connect Timeout` | 15 seconds | Limits opening a connection, including the wait for an available pooled connection. |
| `Command Timeout` | 30 seconds | Default per SQL command; not a request or transaction deadline. |

EF opens the logical connection when a query or write needs it and normally
closes it afterward, returning the physical connection to the driver pool.
An explicit transaction keeps the connection open for its lifetime. The
request's scoped context is disposed at the end of the request; workers use
their own scopes. Distinct connection strings create distinct pools. Do not
log connection strings or increase pool size without measured contention
and a SQL capacity check.

EF **context pooling** (`AddDbContextPool`) is separate and is not enabled.
Each request or worker scope gets its own context and change tracker; driver
connection pooling still applies. Revisit context pooling only after
measurement and verifying that request state cannot survive reuse.

Microsoft references: [SqlClient connection options](https://learn.microsoft.com/en-us/sql/connect/ado-net/connection-options)
and [EF Core context and connection pooling](https://learn.microsoft.com/en-us/ef/core/performance/advanced-performance-topics).

## Azure SQL deployment profile

For App Service for Linux containers or Azure Container Apps with an Azure SQL
database, set these variables on the **backend**:

```text
Database__UseAzureSqlManagedIdentity=true
ConnectionStrings__Operations=Server=tcp:example.database.windows.net,1433;Database=BuildingOperations
```

Replace the endpoint and database. Enable the system-assigned identity on the
backend host and grant it least-privilege database access. The profile rejects
user IDs, passwords, and alternate authentication modes. It sets SqlClient's
managed identity mode, requires encrypted connections with certificate
validation, enables pooling with `Min Pool Size=0`, and enables
`MultiSubnetFailover` for the Azure SQL endpoint. This is separate from browser
sign-in. Run migrations as a separate deployment step with the
required permissions; do not give the runtime identity schema privileges or
start every replica with `--migrate`. Leave the profile unset for local SQL
Server: it keeps the existing connection settings.

Keep one stable connection string per workload across replicas, without
per-request values. Each process starts with an empty pool. The profile
defaults `Max Pool Size` to `20` unless the connection string specifies a cap.
This is a starting point, not a production sizing recommendation: four
concurrent processes with one pool each could use up to 80 connections. Count all live
instances or replicas, including overlapping revisions or deployment slots,
plus other pools, workers outside the API process, and migration traffic.
Choose the cap and scaling limit together using the database's measured
capacity.

The profile uses the driver defaults of 15 seconds for connection acquisition
and 30 seconds per command unless the connection string supplies other positive
values. It disables SqlClient's idle connection recovery retries and does not
retry application writes. Do not enable EF `EnableRetryOnFailure` globally with
the current explicit transactions: a retry policy must replay the entire
unit of work and account for an unknown commit result. Do not compensate for
a connection failure by routinely clearing pools or increasing the cap.

Before production, verify managed identity and TLS on the actual backend
host, then test connection acquisition during scale-out and failover.
Compare SqlClient hard/soft connects, active/free/stasis connections, and
timeouts with database sessions and blocking. The Compose suite cannot
establish those cloud results; the workload measurement and pool tuning
belong to [BE-A02 (#165)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/165).
The app currently uses SqlClient 6.1.6; the Learn article's V2 pool and
configurable idle timeout require 7.1 and are not enabled here.

See [Microsoft's cloud pooling guidance](https://learn.microsoft.com/en-us/sql/connect/ado-net/sql-server-connection-pooling#use-cloud-hosted-pooling-patterns),
[managed identity authentication](https://learn.microsoft.com/en-us/sql/connect/ado-net/sql/azure-active-directory-authentication#use-managed-identity-authentication),
and [EF Core's retry rules for explicit transactions](https://learn.microsoft.com/en-us/ef/core/miscellaneous/connection-resiliency#execution-strategies-and-transactions).

## Local verification

With Rancher Desktop in dockerd mode, run the suite from this worktree:

```powershell
pwsh -File scripts/Test-Backend.ps1 -KeepResults
```

The suite uses disposable SQL. In
[TransactionTests](../../backend.Tests/TransactionTests.cs), one test inspects
the active transaction at save and checks caller-owned rollback. Another
forces a SQL failure during a repair transition, verifies no partial business
or success-audit writes, and retries successfully after removing the fault.
Existing tests cover overlapping leases, billing retries, and worker rollback.

For a manual happy-path check, follow the [Rancher startup guide](../rancher-startup.md)
and use a distinct synthetic Compose project with Local authentication.
At `http://localhost:8090`, report a repair as the synthetic resident, then
sign in as a manager for that building and triage it. Confirm the new status
and history in the repair detail and the matching successful transition in
Audit. Do not install the test trigger in a running development database;
use the isolated suite for rollback.
