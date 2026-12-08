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
