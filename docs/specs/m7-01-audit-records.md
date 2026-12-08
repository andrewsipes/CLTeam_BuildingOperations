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
