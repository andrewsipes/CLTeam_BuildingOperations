# ADR 007: Transactional structured audit capture

- Status: Proposed for review under M7-01 / BE-C09.
- Date: 2026-12-08

## Context

Existing controllers and scheduled work explicitly name audit events, but their
records omit entity types, changes and outcomes. Local sign-in alone records
success; failed transactions cannot retain audit rows in the rolled-back unit
of work. Readings are immutable but have no correction operation.

## Proposed decision

Retain explicit domain event names and enrich new records centrally before EF
SaveChanges accepts original values. Commit successful audit and domain changes
together. Use a separate short-lived database scope for rejected attempts after
the action's transaction has disposed, and explicit authentication hooks for
provider callbacks. Audit-write failures are logged and surfaced, not silently
discarded. Select safe fields explicitly, and redact unrestricted text.

Preserve old records as Unknown where historical evidence is unavailable.
Represent unauthenticated actors as Anonymous, scheduled actors as System, and
authenticated accounts by account ID. Every job invocation gets its own
correlation ID. Unallocated rejected creations identify an OperationAttempt,
with the intended domain entity type in its structured context.

Store reading corrections as immutable additional rows with required reasons,
ordered versions and existing building-lock serialization. Effective values
drive future billing without modifying original readings or issued charges.
Keep the existing SQL immutability protections; extend them to correction rows.

## Consequences

Capture remains application-owned and does not claim coverage of arbitrary
out-of-band SQL writes. Database triggers or external change-data capture would
require a separate decision with the database owner. The existing viewer gains
record details, not the separately tracked full audit-filtering feature.
Failure auditing adds a database write to rejected important operations. If the
audit store itself is unavailable, emit a sanitized critical operational log
and fail the request; do not claim that a durable record exists.

See [the pre-implementation specification](../specs/m7-01-audit-records.md)
for acceptance and regression requirements.

## Hybrid extension proposed, 2026-12-13

The engineer requested SQL triggers alongside application capture and selected
complementary records rather than fallback-only suppression. Extend the decision
above with AFTER triggers on the eleven BE-C09-related tables listed in the
updated specification. Both layers append to Audit in the domain transaction;
`database.*` actions and `ChangesJson.source=DatabaseTrigger` distinguish row
evidence from unchanged semantic business events. Keep application hooks for
sign-ins, rejection, rollback, response failures and scheduled-job outcomes.

Use connection-scoped SESSION_CONTEXT for a single unambiguous pending event's
actor/correlation, and clear it before returning the connection even on failure
or cancellation. Unknown external context stays Unknown and receives a
statement-local generated correlation. This metadata is attribution supplied
by the database writer, not a new authorization or anti-spoofing boundary.
Triggers derive visibility from persisted resource ancestry; a cross-building
move produces an administrator-only record.

Consequences: additional transactional inserts, storage and trigger maintenance;
one business operation may have several distinct row-change records. No flag
suppresses trigger evidence. Explicit frozen allowlists/redaction protect payloads.
A capture failure rejects the associated domain write. A rolled-back or rejected
external SQL write cannot retain a success record; capturing arbitrary failed SQL
attempts would require separate server-level auditing. Audit itself, credentials,
sessions, attachments, outbox and notifications are not trigger-captured.

The schema retains the existing tables/columns and polymorphic soft references.
EF SQL OUTPUT is disabled on newly triggered tables; other immutable-table
settings remain. This extension does not accept this Proposed ADR, change viewer
authorization, deploy migrations, or certify parent billing acceptance.

## SEC-10 extension proposed, 2026-12-18

Reuse BE-C09 rather than introducing a second audit pipeline. Extend its
request-failure boundary to previously unannotated permission denials, retain
existing semantic actions for annotated failures, and suppress duplicate
callback failure records within a request. Unscoped denials remain
administrator-only. The existing JSON context gains the trusted route template,
not the actual path/query, submitted personal data or authentication material.

Emit operational security metadata from persisted failure records and committed
semantic role-change records. Preserve transaction/rollback behavior and the
existing failure-store timeout/error handling. No trigger, table, column,
relationship or normalization decision changes.

Restrict all configured logging rules to application and host-lifetime
categories; do not allow framework debug configuration to expose raw identity,
request, SQL or exception payloads. Safe application diagnostics replace those
unreviewed categories. JSON console scopes stay disabled to exclude ambient
request paths; safe correlation fields remain explicit. This intentionally reduces framework diagnostic detail;
new application log sites still require review, and operations still owns
protected collection and retention. See the [security-event boundary](../architecture/audit-capture.md#sec-10-security-event-coverage-2026-12-18).
This addition remains Proposed and does not accept the ADR or close BE-C09.
