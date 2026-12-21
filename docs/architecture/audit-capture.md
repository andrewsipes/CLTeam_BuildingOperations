# Audit capture and correction history

Part of [M7-01](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/67)
and BE-C09. Design status: [proposed ADR 007](../adr/007-structured-audit-records.md).
The [pre-implementation spec](../specs/m7-01-audit-records.md) defines acceptance.

## Capture boundary

Controllers retain their existing semantic actions through `Changes.RecordAsync`.
`OperationsDbContext` enriches added audit entries before EF accepts original
values. Within an audited unit of work it also captures required domain entities
created as side effects, such as a resident invitation's role assignment.
Structured changes identify each changed entity, operation and safe before/after
fields. Changes and success records share one transaction.

Lease draft creation records `lease.draft_created`. `lease.activated`
captures the draft removal and effective lease insertion under the same
resource ID. The hybrid SQL capture on `Leases` still observes the effective
lease insertion; draft storage uses application capture only.

Lease terms capture currency and deposit in structured application audit.
Notes are redacted; the SQL lease trigger keeps its existing field allow-list.
Application audit captures `lease.renewal_drafted`, `lease.draft_cancelled`,
and `lease.terminated`, including the predecessor or date change. Termination
reason is redacted. A shortened occupancy is audited in the same transaction.
The scheduler records `lease.ended` as a System event with before/after
`EndedAt`, the building scope, and the worker run correlation.

`SessionService` records successful local and Microsoft sign-ins with session
creation, without storing session identifiers or tokens in audit. Request
metadata identifies important operations for failure capture, including
automatic validation, CSRF, authentication, rate limiting, authorization,
concurrency and database failures. The failure writer uses an independent scope
after the operation unwinds, so rolled-back success records cannot masquerade as
committed changes. Provider rejection hooks cover the Microsoft callback.
Scheduled operations use one unique correlation ID per invocation and identify
the system explicitly; a failed invocation records a failed ScheduledRun.

An unallocated rejected creation has no domain entity yet. Its record identifies
an `OperationAttempt` with a unique ID and the intended entity type in its change
set. A known target retains its actual route entity type and ID. Anonymous and
authenticated-but-unresolved actors remain distinct from System.

This captures application operations, not arbitrary external SQL writes.
Existing SQL audit immutability protections remain authoritative for storage.

## Sensitive fields and failure behavior

`AuditCapture` uses explicit per-entity scalar field lists. Passwords, credential
hashes, session IDs, provider codes/tokens, binary contents and unrestricted
personal/free text are never serialized. Text changes are marked `[redacted]`;
the authorized operational record remains the source for that content.
Correction reasons remain in manager-only correction history, not generic audit.
Failure records retain safe status/error codes, never request bodies, exception
messages or a fictional after-state. Rejected/rolled-back operations have
`committed: false`. A failure after a known commit retains `committed: true`
and the correlated success record; a response failure must not imply rollback.

Unverified building IDs supplied with rejected requests are not used to scope
audit visibility. Those failures are visible in the administrator's global
viewer, not another building's feed. Existing manager/building and
administrator/global authorization stays in force.

Failure persistence has its own bounded timeout independent of request
cancellation. A failed audit write is surfaced and logged at Critical with the
correlation ID and sanitized exception metadata; it is not silently discarded
or reported as durable. Database outage evidence may exist only in operational
logs until the store recovers.

## Corrections and issued billing

`ReadingCorrections` is an append-only sequence linked to an immutable original
reading. Each correction stores previous/effective values, required reason,
sequence and UTC time. Manager authorization, optimistic expected sequence and
the existing building lock prevent lost corrections and races with billing.
EF and SQL reject updates/deletes of correction rows.

Reading responses expose effective value, original value and correction
sequence. Neighbor validation and billing use effective values. Changed charges
change the existing preview fingerprint. An issued boundary blocks corrections;
issued statements and lines are never rewritten.

## Read contract

`GET /api/v1/audit` returns the existing paginated record with additive entity,
actor kind, outcome and JSON change-set fields. The viewer shows all required
fields, explicit UTC, expandable changes and correlation IDs. Legacy rows keep
their original fields and receive Unknown metadata; no history is invented.
Full M7-03 filtering and direct SQL change-data capture are separate work.

## M7-03 viewer extension (2026-12-08)

The [M7-03 spec](../specs/m7-03-audit-viewer.md) extends the historical read
contract above. Entity type/ID, actor, action, instant range and metadata search
are composable SQL predicates applied only within the previously authorized
building/global query. Actor names resolve through account/person joins within
that query; there is no separate unscoped identity lookup. Search excludes JSON
change sets. EF executes filtering, deterministic timestamp/ID ordering,
Skip/Take and filtered totals; the browser never downloads the whole audit log.

The viewer submits filters on Apply, converts inclusive UTC calendar dates to
an exclusive next-day upper bound, and resets pagination for query/scope/size
changes. Administrators can explicitly select the global scope for unscoped
authentication/failure records. Managers retain explicit building authorization.
The read path is not cached, writes nothing and does not change SQL immutability,
capture, deployment topology or ADR 007's Proposed status.

### Dropdown options follow-up (2026-12-08)

The read-only `audit/filter-options` endpoint queries distinct entity, action
and actor metadata across the authorized scope in SQL. It shares the audit
record authorization/projection helper, returns no change sets or full records,
and does not enumerate an unscoped directory of users. The viewer reloads
options on scope or data refresh and discards obsolete responses. Native
dropdowns retain Custom value inputs for existing text-filter behavior.
No persistence, caching, authentication or ADR status changes are introduced.

## Complementary database capture extension (2026-12-13)

This update supersedes the application-only/direct-SQL exclusion above for
committed writes to the eleven tables listed in the
[updated specification](../specs/m7-01-audit-records.md#hybrid-capture-extension-2026-12-13-be-c09).
The trigger-only migration adds no tables or columns and preserves immutable
guards. Each affected row appends a distinct `database.*` action in Audit;
`ChangesJson.source` is `DatabaseTrigger`. Existing semantic events and failure
hooks remain separate and unchanged. Successful records roll back with domain
writes; triggers cannot durably capture rejected external SQL attempts.

`OperationsDbContext` holds the same physical connection throughout SaveChanges,
sets `BuildingOperations.AuditContext` using a parameterized SESSION_CONTEXT
call, then clears it in finally with cancellation-independent cleanup. Explicit
caller transactions remain caller-owned. Cleanup failures surface and evict the
affected SqlClient pool rather than releasing potentially contaminated sessions.
Raw SQL outside this save boundary has Unknown actor metadata unless its writer
explicitly supplies context; generated `sql:` correlation covers a statement,
not an inferred request or full transaction.

Allowlisted database snapshots retain SQL enum ordinals, redact text and exclude
credentials and idempotency/session keys. Scope derives from the persisted row
or its parent; cross-building updates are global/admin-only. SESSION_CONTEXT
does not authorize access or prove a writer's claimed account identity.

The audit viewer already displays extensible action labels and the common
`changes[]` shape. Its endpoint schemas, generated client types, filters and
authorization are unchanged. The new action values are additive audit data.
The [data model](data-model.md) and [dictionary](data-dictionary.md) document
this deliberate second evidence layer without inventing new FK relationships.

## SEC-10 security-event coverage (2026-12-18)

Part of [SEC-10 #214](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/214).
This increment reuses BE-C09's writer, semantic records and triggers; it does not
reimplement its capture, viewer, migration or pending acceptance work.

The existing failure middleware additionally captures 401/403 responses and
domain exceptions on operations without `AuditOperation` metadata. Such an
attempt has action `access.denied`, entity type `OperationAttempt`, a generated
resource ID, and no building scope. Annotated operations keep their existing
action and target; no second denial record is added. A request-local marker
prevents duplicating an already recorded Microsoft callback rejection. Failed
attempts retain server correlation, UTC, resolved account/anonymous attribution,
safe status/code and the developer-defined route template, never concrete URLs,
query values, submitted identities, bodies, headers or file contents.

`SecurityEventLog` emits allowlisted metadata for failed sign-ins, permission
denials and failed role mutations after the failure record persists. Successful
role grants, edits and revocations are logged from the existing semantic audit
records only after `Changes.CommitAsync` succeeds, including invitation grants
already synthesized by BE-C09. Rolled-back changes do not emit success logs.
Operational records contain event/action, pseudonymous account/resource IDs,
outcome/status and correlation; they do not serialize changes or contact data.
Personal/free-text audit changes continue to use BE-C09's `[redacted]` marker.

The logging policy permits `Program`, `BuildingOperations.*` and host-lifetime
categories only. Every configured provider/category rule is constrained by this
boundary, including more-specific Trace overrides. Framework HTTP, identity,
EF and backchannel messages/exceptions are excluded rather than passed through a
best-effort text masker. Application-owned request summaries, safe exception
metadata, security events and cache diagnostics remain available at configured
levels. Nonstandard HTTP methods are summarized as `OTHER`. JSON console scopes
remain disabled even if configuration enables them: ambient framework scopes
can contain concrete request paths. Correlation is retained explicitly in the
safe structured fields. New application log sites require review; this is not
a universal sanitizer for arbitrary messages
added within the application namespace or an external log-collection policy.

The new rows use the existing append-only Audit schema, JSON aggregate,
polymorphic soft references and admin-only failure visibility. No new SQL
constraint, index, ERD relationship, endpoint or typed response field is added.
Audit-store outages still surface sanitized Critical diagnostics and fail the
request; no durable audit or protected central sink is implied during an outage.

Local validation on 2026-12-18 passed 332 SQL-backed API, local/Microsoft
authentication, hybrid-audit and logging-policy regression cases before the
final JSON-scope exclusion. After that exclusion, 35 focused security-event,
formatter and OpenAPI contract cases passed, including the unchanged
authentication/bearer-rejection assertions. Those two authorization tests now
reuse the isolated SQL fixture because rejected requests persist audit records;
the remaining metadata-only contract tests still need no database.
The retained TRX files are
`artifacts/tests/_9aa641913d74_2026-12-18_20_52_58_net10.0.trx` and
`artifacts/tests/_a14dd88265d6_2026-12-18_21_22_22_net10.0.trx`.
ARC-08 checker tests passed 39/39; compatibility against Preview
`3e373df3cd945a668c29893f4823f1226f2aefea` reported 119 operations, zero failures
and 40 existing metadata gaps.
These results do not verify hosted Entra or central log custody/retention.
