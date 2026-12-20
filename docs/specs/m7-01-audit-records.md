# M7-01 audit record implementation specification

- Version: 1.0, 2026-12-08, recorded before implementation.
- Work item: [M7-01](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/67).
- Backend contract: BE-C09; extends [M7](m7-audit-and-reporting.md).
- Baselines inspected: preview `8a268c44db35a8d805aa0e18f76d32fa58ee991c`;
  main `aab77de6d2835ee912275f60838b47f1be38e484`.

## Required behavior

Capture successful and failed sign-ins, role changes, leases, work-order changes,
meter readings and corrections, billing runs, statements, payments and
announcements. Every new record identifies its actor kind/account, UTC time,
entity type/ID, action, structured changes, outcome and request/job correlation.
Existing action names, authorization, idempotency, append-only guarantees and
post-commit cache invalidation remain unchanged.

Successful changes are enriched centrally at EF SaveChanges, using tracked
original/current values, and persist in the domain transaction. Failed requests
are recorded independently after rollback, with safe error codes and no claimed
committed after-state. Do not copy request bodies, passwords, provider tokens,
session identifiers, attachment contents or unrestricted personal/free text.
Use explicit scalar allowlists; identify redacted text changes without its value.
Distinguish account, system, anonymous and unknown actors. Failed sign-in
identities are anonymous unless an identity has actually been authenticated.

For rejected creation requests without an allocated entity, identify an
OperationAttempt rather than inventing a domain entity. Include the intended
entity type in its structured change set. Preserve historical audit rows and
label unavailable historical fields Unknown; do not fabricate before/after data.

## Reading corrections

The existing application has no correction operation. Add a manager-only,
reason-required, append-only correction linked to the original reading. Preserve
the original value and the ordered correction chain. Serialize corrections,
reading insertion and billing issuance with the existing building lock. Reject
corrections at or before any issued billing boundary, stale correction versions,
negative values and values inconsistent with adjacent effective readings.
Use latest corrected values in reading responses, subsequent validation and
billing calculations; changed charges invalidate billing-preview fingerprints.
Do not introduce a plausibility-threshold policy or rewrite issued statements.

## Viewer and evidence

Expose the added fields through the existing scoped, paginated audit endpoint
and viewer. Preserve administrator/global and manager/building access; failures
without an authorized building scope are administrator-only. Show structured
before/after details and outcomes, including honest Unknown legacy fields.
Do not expand this work into the separate M7-03 filtering feature.

SQL-backed regression evidence must cover required event families, local and
synthetic Microsoft sign-in success/failure, safe redaction, rolled-back failure
capture, actor/time/correlation, statement issuance and idempotent retries,
correction history/authorization/concurrency/effective billing, and immutable
storage. Regenerate OpenAPI and client types; run frontend checks and existing
backend tests. Report commands and actual outcomes, not assumed completion.

## Architecture and review

See the proposed audit ADR. This is application capture, not a database-trigger
replacement or direct-SQL change-data-capture promise. Existing immutable-history
triggers remain. No new dependency or database-owner-approved CDC mechanism is
assumed. Human review remains required; use non-closing issue references.

## Implementation clarifications, 2026-12-08

Successful no-op submissions retain their existing behavior and record equal
before/after values. Where EF performs no write, the operation is `Unchanged`;
existing concurrency enforcement may still write a `Modified` row with equal
values. If a request fails after a known commit, retain both its committed success
record and a correlated failure with `committed: true`; do not misrepresent
response failure as rollback.

## Hybrid capture extension, 2026-12-13 (BE-C09)

The engineer selected complementary database-change and application-event records.
This intentionally extends the original application-only capture boundary; it is
not fallback suppression. Existing business actions, authentication failures and
job outcomes remain application-owned.

Add SQL Server AFTER INSERT/UPDATE/DELETE triggers on Roles, Leases, WorkOrders,
History, Readings, ReadingCorrections, BillingRuns, Statements, StatementLines,
Payments and Announcements. Capture one row per affected entity, including
multi-row statements and writes outside EF. Retain all immutable-history
triggers; rejected writes and rolled-back transactions must not leave successful
database-change records. This is not SQL Server Audit or capture of failed
external SQL attempts.

Use the existing Audit store, `database.<EntityType>.inserted|updated|deleted`
actions and a `DatabaseTrigger` source in ChangesJson. Before/after snapshots use
explicit scalar allowlists and redacted text, never credentials, session IDs,
payment idempotency keys, binary contents or unrestricted personal text.
Database snapshots retain persisted enum ordinals; application snapshots retain
their established enum names. These are distinct evidence layers, not two
instances of the same business action.

On each EF save, propagate a single unambiguous pending success event's actor
and correlation through the connection's `BuildingOperations.AuditContext`
SESSION_CONTEXT key. Clear it on success, failure and cancellation before the
connection is released, including caller-owned open connections. No suppression
flag is allowed. Without unambiguous metadata, record Unknown/null attribution
and generate a `sql:` correlation per triggering statement; never invent an
authenticated actor or claim cross-statement correlation. Explicit external
SQL metadata can correlate a maintenance operation but is caller-supplied, not
proof of authenticated end-user identity. Invalid metadata must reject the write.

Derive building scope from persisted rows and ancestor relationships. Changes
crossing building scopes are administrator-only. Unscoped records remain global;
request metadata must not grant building visibility.

No new endpoint, response field, filter parameter or frontend redesign is needed.
Existing extensible action labels and structured changes render both layers.
Regression evidence must cover correlated application/database records through
the scoped audit read contract, every covered table, direct SQL multi-row
changes, zero-row statements, rollback, redaction, invalid metadata, connection
context cleanup and migration upgrade/downgrade. Existing application regression
assertions continue to check business events separately from database events.

## SEC-10 coverage increment (2026-12-18)

Work item: [SEC-10 #214](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/214).
Checked Preview `3e373df3cd945a668c29893f4823f1226f2aefea` and Main
`d6d2cd42d320769a2423d2a514f62be58f082e39`. The engineer requested that
this increment not duplicate #105: retain its writer, semantic capture,
complementary SQL triggers, redaction allowlists and viewer authorization.

Capture and log previously unannotated 401/403 permission denials through the
existing failure writer. Retain the existing action for annotated operations
and produce exactly one failure record per request, including Microsoft
callback rejection. Unannotated denials use `access.denied`/`OperationAttempt`;
never derive building visibility or authenticated identity from submitted data.

Log failed sign-ins, permission denials and role changes using safe
event/action/outcome/status, account/resource GUIDs and server correlation.
Role success logs must follow successful commit, not SaveChanges in a
transaction that may roll back. Never log passwords, tokens, cookies,
submitted identities, full contact data, raw URLs/query strings, bodies,
exception messages or file bytes. Continue marking personal/free-text changes
`[redacted]` in the existing audit snapshots rather than adding partial-PII copies.
Constrain configured logger rules to reviewed application/host-lifetime
categories even when framework/provider Trace overrides are present.
Keep JSON console scopes disabled even if configuration enables them, because
ambient request scopes may contain concrete paths; use explicit safe
correlation fields instead.

Focused evidence must cover anonymous challenge and authenticated unannotated
denial, unchanged annotated failures without duplicate rows, committed role
grant/edit/revoke and rejected role writes, local and synthetic Microsoft
failures, correlation/status preservation, and absence of synthetic sensitive
markers from formatted logs, structured fields and audit context. Existing
BE-C09 SQL-backed audit/rollback tests remain regression requirements, not
reimplemented acceptance work.

No endpoint/status/header, typed response schema, trigger or database schema
change is intended. New action/context values are additive data in the
existing extensible audit contract. See the [architecture boundary](../architecture/audit-capture.md#sec-10-security-event-coverage-2026-12-18)
and Proposed ADR 007. Hosted Entra, central log custody/retention and arbitrary
out-of-band SQL attempts remain outside this local implementation evidence.
