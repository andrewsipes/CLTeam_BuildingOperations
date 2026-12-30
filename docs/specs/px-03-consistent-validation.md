# PX-03: consistent client and server validation

- Work item: [PX-03 #197](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/197).
- Status: approved scope; implementation and verification pending.
- Authorship: Copilot-assisted specification. Ryan approved the scope below
  and explicitly authorized committing this specification before code changes
  on 2026-12-30. This does not establish personal AI-03 authorship or AI-04 credit.
- Checked Preview: `454a11ec0ac89a5f8c3601b044800e8dae848a24`.
- Compared Main: `ff238f44d617d909114a0ce756c59c028f24e952`.
- The existing PX-03 branch starts clean at that Preview revision.

## Problem and agreed scope

The requirement is: "Validate on both the client and the server, with
consistent field-level messages." FE-C05 #91 already supplies React Actions,
pending/duplicate-submit protection, retained values, server field errors and
first-invalid focus. BE-C05 #101 already supplies safe centralized errors.
Extend these mechanisms rather than replace them.

Ryan approved applying a shared request-validation policy across API-backed
forms, retaining server-only authorization, state and domain rules. Native
browser bubbles currently use different wording from MVC. The shared field
matcher also discards parent/index paths, so one nested error can mark other
fields with the same final name.

Open PX-01 PR #377 changes shared files and currently needs target integration.
Ryan approved proceeding independently from current Preview, avoiding pagination
changes and rechecking integration later. Do not merge that unapproved feature,
repair its conflicts or change its collection behavior as part of PX-03.
Recently merged M3-08 #378 adds a PDF form; preserve its upload authority,
file/content checks, pending state and safe error behavior.

## Client/server contract

- MVC remains the authoritative request validator. Keep routes, request
  shapes, validation limits, enum/binding semantics, authorization order and
  success payloads unchanged.
- Use one safe message policy for standard required, length, format and range
  validation. Export that policy as OpenAPI metadata and generate its frontend
  representation using existing tooling, without a new external dependency.
  Generation/check commands must detect stale output.
- Standard request-validation message wording intentionally becomes consistent;
  document that error-prose change in API conventions. Preserve correlated
  HTTP 400 ValidationProblemDetails, its errors dictionary and safe title.
  Do not expose rejected values, parser exceptions or stack traces.
- Preserve existing 409 conflicts, 422 domain errors and their codes/details.
  Authorization, concurrency, stored-state checks, file-content validation and
  financial/lifecycle rules remain server-authoritative. Existing client-only
  cross-field callbacks remain supplementary feedback, not permission checks.
- Shared API forms validate rendered, enabled controls before sending a write:
  required/whitespace, length, applicable format, number bounds/precision and
  declared date/pattern constraints. Produce inline errors and focus the first
  invalid control rather than competing native browser bubbles.
- Retain native constraint attributes as declarative limits and accessibility
  metadata. Audit relevant field aliases and format/limit omissions; do not
  silently invent tighter business limits or loosen existing server rules.
- Match normalized complete field paths, including array indexes and JSON-root
  prefixes. Exact paths take precedence; allow an unambiguous request prefix
  only when it cannot assign an error to another nested field. Unmapped errors
  stay visible in the form alert.
- Failed client or server validation preserves drafts, selected files and retry
  values. Editing clears obsolete feedback; valid submissions preserve pending,
  duplicate-submit, success and dialog-focus behavior.

## Architecture, persistence and security

Update Proposed ADR 006 and the rendering strategy for the shared validation
flow without accepting the ADR. Assess SEC-01: client validation improves
feedback but does not replace backend validation or create a trust boundary.
Generated policy metadata contains only public rule messages, never submitted
values. No browser storage, logging of drafts, new service, secret or destination.

Review the data model/dictionary; no persistence, query-access-path, schema,
index, ERD relationship, normalization/embedding, transaction or pooling change
is intended. No migration or performance claim is needed. Runtime/package
pins remain unchanged; document generation-command changes and actual checks.
Synchronize API conventions, OpenAPI/client artifacts and focused tests.
Keep existing ARC-08 legacy metadata gaps visible.

## Acceptance and verification

1. Shared forms reject representative invalid required, whitespace, length,
   format, range and precision inputs without a write; valid inputs still submit.
2. Representative direct API requests rejected by MVC use the same policy
   messages as the client. Include nested request arrays, contact formats and
   numeric bounds. Assert 400, safe problem title/errors and trace/header
   correlation; preserve representative 409/422 behavior.
3. Distinct nested fields and repeated names receive only their own errors.
   JSON-root/case/prefix normalization must not merge array indexes. Unmapped
   problems remain visible; first-error focus follows rendered form order.
4. Pending/duplicate guards, retained drafts/files, correction/retry, existing
   repair/billing callbacks, lease uploads and permission tests remain valid.
5. Add focused component/unit and real-SQL/API tests. Use synthetic real-browser
   evidence for client rejection, inline/focus feedback, server rejection,
   retained values, pending protection and successful correction. Synthetic
   browser checks do not establish hosted acceptance.
6. Run generated-client/policy freshness, ARC-08 tests/checker against refreshed
   Preview and inspect its coverage/gap report. Run applicable lint, formatting,
   typecheck, frontend/server tests, production build and isolated SQL tests.
   Record exact commands/results and runtime differences; do not infer execution
   from generated contracts or a passing documentation checker.

No implementation commit, push, pull request, issue closure, Done transition
or ADR acceptance is authorized by the specification-only commit approval.
