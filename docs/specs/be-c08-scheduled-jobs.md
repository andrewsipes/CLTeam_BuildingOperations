# Spec: BE-C08 reliable scheduled operations

- Spec author(s): Copilot-assisted draft; maintainer review pending.
- Work item and requirement IDs: BE-C08 / #104.
- Implementation PR(s): BE-C08 topic branch targeting Preview; see the linked
  work item's Development links.
- Evidence: [scheduler tests](../../backend.Tests/ScheduledOperationsTests.cs)
  and the acceptance evidence below.

Part of [BE-C08 (#104)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/104).
Implementation baseline: Preview `7557909cb09389676b57fa0bec28c3fa25fa10e6`;
Main compared at `d6d2cd42d320769a2423d2a514f62be58f082e39`.
This is a bounded extension of existing jobs, not completion of the M3-M6
backlog or a hosted deployment claim.

## Problem and users

Managers and residents need lifecycle events to run reliably without duplicate
notices, and administrators need observable success/failure rather than silent
background work. Extend the existing implementation without changing audience,
financial, maintenance or HTTP contracts.

## Existing behavior and integration plan

Keep the API-hosted 30-second worker, transaction-owned SQL application lock,
fresh context per worker attempt, transactional audit/outbox/delivery, and
existing instance-local administrator dashboard health. Do not introduce a
scheduler package, database table, HTTP endpoint, or dependency.

- Natural lease ending respects the exclusive UTC date and existing unit
  guard; cancelled, early-terminated, already-ended leases and drafts remain
  excluded. The worker can record a natural ending after the unit is archived;
  expired leases must not block the scheduled batch. Archived units are
  excluded from reminder selection and the guarded recheck. Expiry reminders
  keep the M3-06 audience and one-per-lease/account
  identity, but select at most 100 distinct leases with pending recipients
  per run. Subsequent runs must drain the remaining candidates.
- SLA breaches notify enabled managers/administrators once per due-time
  breach. Resolved/Closed/Cancelled work does not breach.
- Auto-close preserves the seven-day minimum and configured longer deadline.
  Its event identity includes the resolution timestamp, so a manager's later
  reopen/resolve cycle can produce a new close notification without
  duplicating a repeat of the same close.
- Overdue statements require an unpaid balance strictly after the UTC due
  date. Recheck under the same statement-row guard as payments so a payment
  committed before that guard cannot generate a false overdue notice.
- Announcements publish only within their live interval and expire at its
  exclusive end. Missed intervals expire without stale publication, and
  withdrawn notices remain excluded. Audience rules are unchanged.

## Edge cases and failure modes

Return internal committed-run statistics from the scheduler. After commit,
write five structured Information records, identified by `JobName` and
`RequirementId`, and a batch summary with all operation/delivery counts. Each
record includes the shared run ID, batch UTC start/end, Success outcome,
confirmed commit and committed state-change count. Zero counts identify a
successful no-op, not an unexecuted job.

On failure, write five `BatchFailed` records with `CommitConfirmed=false` and
unknown (`null`) counts, plus the existing redacted error and independent
failure audit. Their run/correlation ID is shared. These are batch outcomes:
the five jobs share one transaction, so an earlier evaluated job must not be
reported as individually successful, and a later job might not have been
attempted. A pre-commit failure rolls back business/outbox/success-audit
changes. A commit-acknowledgment error is not proof of no committed effects;
the failure record alone cannot establish database state. Retry in a fresh
scope using the existing state/key-based duplicate suppression.

Shutdown cancellation produces five `Cancelled` records without claiming a
commit, counting uncommitted changes, or recording a false processing failure.

`LeaseReminders` counts newly enqueued recipient notifications, not selected
leases; `NotificationsDelivered` counts committed inbox rows, including
previously pending outbox work. The other counters count state transitions.
Use logger category `BuildingOperations.Shared.OperationsWorker` at
Information level for successful runs; the default application configuration
enables it. Failures use the existing `scheduled_processing_failed` Error
event and independent `scheduled.run` failure audit.

For last-run evidence, filter this category by the following stable job names,
then select the newest batch start and its outcome. Batch timestamps cover the
shared attempt, including lock waiting; they are not individual job durations.
State-change counts exclude recipient notifications; join the batch summary by
`RunId` for reminder/delivery counts.

| Requirement | JobName | Committed state-change count |
| --- | --- | --- |
| M3-06 | `lease_expiry` | Naturally ended leases |
| M4-10 | `sla_breach` | Newly flagged work orders |
| M4-11 | `work_order_auto_close` | Newly closed work orders |
| M5-08 | `overdue_statements` | Newly flagged unpaid statements |
| M6-02 | `announcements` | Publications plus expirations |

Health remains instance-local and resets on process restart; logs require the
deployment's normal collection/retention. Neither is a durable cluster-wide
job-history table. No email, SMS, or external delivery is added.

The SQL job lock serializes worker instances and releases on rollback/crash.
Shutdown cancellation produces no success record or false failure audit.
The existing 500-row inbox delivery batch can leave pending outbox work;
later runs drain it. No minimum throughput, recipient-fan-out cap or
permanent-failure/dead-letter mechanism is claimed.

## Acceptance criteria (Given / When / Then)

- Given two worker scopes, when eligible jobs run concurrently and repeat,
  then committed transitions/events occur once and reruns report zero new
  effects (BE-C08).
- Given a reopened and newly resolved repair, when its next valid close
  deadline passes, then it receives one new automatic-close event (BE-C08).
- Given 101 reminder-eligible leases with pending recipients, when jobs repeat,
  then each run selects at most 100 leases and the remainder progresses
  without duplicate notices (BE-C08, preserving M3-06).
- Given an unpaid candidate paid before the statement guard is acquired,
  when the worker rechecks balance, then no overdue event is generated
  (BE-C08, preserving M5 payment serialization).
- Given exact UTC publish/expiry/due/end boundaries, when jobs run, then
  only eligible transitions happen (BE-C08, preserving M3-M6).
- Given a delivery failure, when the actual worker retries after recovery,
  then the failed batch rolls back, failure evidence remains, and only the
  committed recovery produces five named Success records and a summary with
  operation counts (BE-C08).
- Given a worker blocked on another instance's job lock, when shutdown
  cancels the attempt, then each job records Cancelled without a success,
  false failure audit, or committed business/outbox effects (BE-C08).

## API contract (endpoints, payloads, errors)

No route, authorization, payload, response/status, header, money/date format,
OpenAPI or generated-client changes. The scheduler result is internal, not
an HTTP response. Existing dashboard health fields are unchanged. Moving the
payment lock into a shared helper preserves its SQL and transaction order.

## Data changes (entities, migrations, indexes)

No columns, entities, indexes, constraints, ERD or migrations. Existing
auto-close keys/history remain; only future automatic-close events use the
resolution-aware key. Rollback of the application does not undo committed
business effects or turn a historical overdue marker into a live balance.
The transaction, model/dictionary, ADR and threat-model notes are maintained
with this implementation.

## Test plan and acceptance evidence

Use real disposable SQL for reruns, concurrent worker instances, batch
progress, payment contention, clock boundaries, rollback and recovery. Verify
the actual worker's success/failure logs and health, not just direct method
results. Keep the existing lease-reminder, lease-ending, announcement,
maintenance, audit, cache and authorization regressions.

Before fixes, new SQL regressions reproduced both gaps: a second resolution
produced only one close notification overall (expected two), and a reminder
run processed 101 new leases (expected at most 100). Results:
`_7158eeb672f1_2026-12-22_13_34_00_net10.0.trx`, 2/2 failed as expected.
Before the per-job logging refinement, the scheduler/payment regression
selection passed 20/20:
`_a7a1cc320d3c_2026-12-22_13_50_50_net10.0.trx`.

The final expanded selection passed **27/27**, including seven new SQL
regressions and existing lease, maintenance, billing, announcement,
authorization and cache cases:
`artifacts/tests/_7f561e47daf8_2026-12-22_14_01_37_net10.0.trx`.
The real-worker tests assert five named Success records after commit, five
BatchFailed records after an injected delivery failure, and five Cancelled
records during lock contention. They verify matching run IDs, UTC times,
unknown versus committed counts, rollback/recovery, and private-error exclusion.
No hosted or full-backend-suite result is claimed.

**Preview integration follow-up (2026-12-22):** the earlier hosted run and
the combined-branch SQL selection reproduced a shutdown race: cancelling
an executing SQL command can produce SqlClient error 0 instead of
`OperationCanceledException`. Normalize only when every reported SQL error has
number 0, class 11 and state 0 and the supplied token is cancelled. The driver
was observed returning two identical cancellation errors; requiring exactly
one incorrectly retained the failure classification. Other SQL errors
retain failure auditing and `BatchFailed` reporting. The cancellation
regression now waits for SQL to confirm the blocked session before shutdown,
rather than relying on process-local Running state. Before the fix, this
deterministic regression failed with five `BatchFailed` records and SQL error 0:
`artifacts/tests/_fd4b905e835a_2026-12-22_16_17_28_net10.0.trx`.

After the correction, the original filter below extended with
`|FullyQualifiedName~IndexTuningTests` passed **29/29**, including cancellation,
real-worker failure/recovery and both inherited DB-C05 index tests:
`artifacts/tests/_f5e11fccf76a_2026-12-22_16_28_24_net10.0.trx`.
API-checker regressions remained **41/41**; compatibility remained **131**
operations with the same 39 existing metadata gaps. Migration policy passed
with Preview's **24** migrations and unchanged integrated history.
Final changed-file C# whitespace checks passed for both projects;
all **265** local links in the eleven changed Markdown files resolved.
These results supersede the earlier local validation counts, not its dated
failure evidence. Hosted integration-head CI is recorded in the PR.

Executed from the repository root:

```powershell
.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~Scheduled|FullyQualifiedName~LeaseExpiry|FullyQualifiedName~JobHealth|FullyQualifiedName~AutoClose|FullyQualifiedName~Payment|FullyQualifiedName~SettledLeaseReminderScan|FullyQualifiedName~AnnouncementsCanBeEdited|FullyQualifiedName~PublishedAnnouncementEdits|FullyQualifiedName~FloorTargetedAnnouncements|FullyQualifiedName~CacheInvalidates'
node --test scripts/api-conventions.test.mjs
node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md
.\scripts\Test-MigrationPolicy.ps1 -BaseRef origin/preview
```

API-checker unit tests passed **41/41**; compatibility passed across **131
operations**, with 39 pre-existing unresolved success-metadata gaps reported,
not fixed or counted as new API changes. Migration policy passed with the
same **23** versioned migrations. All **256** local links in the changed
documentation resolved. Changed-file C# whitespace verification passed in
the existing pinned .NET 10 SDK for both backend projects, including the
new source/test files.

### Screenshot acceptance mapping

| Acceptance row | Implementation and regression evidence |
| --- | --- |
| Timer service/equivalent | Existing `OperationsWorker : BackgroundService`, 30-second timer, fresh DI scope each attempt; actual worker failure/recovery and cancellation tests |
| Every job rerunnable and observable | SQL application lock, transactional flags/audit/outbox, unique recipient keys; concurrent/no-op tests plus five named outcome records asserted on the real worker |
| M3-06 | Existing UTC reminder/ending rules and scoped manager/resident audience; exact boundaries, upcoming tenants, amendments, rollback/retry and 101-lease backlog tests |
| M4-10 | Existing overdue-SLA flag and due-time/recipient event key; concurrent boundary/no-op test and actual worker recovery |
| M4-11 | Seven-day minimum, reopen-aware resolution key; original seven-day regression plus second-resolution regression |
| M5-08 | Strictly past due and unpaid balance under payment's statement guard; paid/part-paid boundary cases and controlled concurrent-payment regression |
| M6-02 | Live-window publication and exclusive expiry, no stale publication; boundary/no-op test plus existing edit, withdrawal and audience regressions |

Relevant contracts: [M3](m3-occupancy-and-leases.md),
[M4](m4-maintenance-lifecycle.md), [M5](m5-utilities-and-billing.md),
[M6](m6-announcements-and-notifications.md),
[transactions](../architecture/sql-transactions-and-pooling.md), and
[API conventions](../architecture/api-conventions.md). No financial content,
permission, page/response schema, ERD, column, index or migration changes.

## Open questions

Human review/acceptance, hosted CI and deployment remain pending.
Central log retention and durable cluster-wide history are not implemented.
