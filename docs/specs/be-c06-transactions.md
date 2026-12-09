# Feature spec: Backend transactions and SQL connection pooling

- Work item: [BE-C06 (#102)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/102)
- Baselines: Preview `1ad9bb4`, main `aab77de`.
- Author: GitHub Copilot; human review pending.

## Scope

Reuse the EF Core SQL Server provider and existing explicit workflow
transactions. Make the shared write helper start an explicit transaction when
no caller owns one, so related domain, history, audit, and outbox writes have a
clear commit boundary even when they use one `SaveChangesAsync` call. Preserve
caller-owned transactions, locks, and isolation choices. Mark audit committed
and invalidate the local cache only after a successful commit, as required by
[#298](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/298) and
[#296](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/296).

Document the effective SQL connection pool and timeout defaults, the request
connection lifecycle, and why EF Core context pooling is not enabled. Do not
change pool sizes, add a new provider, or claim tuning benchmarks. The
[database engine decision](../adr/002-database-engine-and-hosting.md) remains
applicable. DB-C07's broader isolation review is separate.

## Acceptance and verification

- Shared writes open an explicit transaction before saving; workflow
  transactions remain caller-owned and are not nested.
- A forced failure during a real SQL repair transition leaves work order,
  history, success-audit, and outbox rows unchanged; the independent
  correlated failure audit says the transaction did not commit. Removing the
  test fault lets the same operation commit.
- Verify with the real-SQL backend suite, including concurrency, audit,
  cache, and OpenAPI checks. Document a reproducible synthetic local workflow.

No API, frontend, authentication, migration, or schema changes.

The [maintenance lifecycle](m4-maintenance-lifecycle.md) and
[structured audit capture](m7-01-audit-records.md) requirements remain
unchanged: keep their transitions, authorization, and success/failure
outcomes when changing the transaction boundary.

See the [architecture note and local verification steps](../architecture/sql-transactions-and-pooling.md).

**2026-12-09 follow-up:** The backend applies the Azure SQL profile at runtime
only when `Database__UseAzureSqlManagedIdentity=true`. It uses system-assigned
managed identity, certificate validation, and bounded connection pooling;
local defaults and EF retries are unchanged. Tests inspect the configured EF
connection and reject conflicting settings without connecting to Azure.
Host selection, identity provisioning, and live load/failover tests remain
deployment work. The data model and dictionary are unchanged.
