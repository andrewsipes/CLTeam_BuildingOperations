# API conventions (ARC-08)

Authoritative contributor reference for the current API, maintained with
[the generated OpenAPI contract](../openapi/v1.json), not independently of it.
See the [scope and verification spec](../specs/arc-08-api-conventions.md).
This records existing behavior; it does not introduce headers or a new API version.

## URI naming and versioning

Application resources use `/api/v1`, lowercase kebab-case path segments,
plural collections, GUID identifiers, and nesting where the parent defines
scope. Named projections/commands such as `/dashboard`, `/audit`,
`/billing-runs/preview`, and authentication routes are intentional exceptions
to plural collections, not a second naming system. `/health/live` and
`/health/ready` are unversioned infrastructure endpoints. CSV exports retain
their documented `.csv` suffix, for example `/buildings/{id}/work-orders.csv`.

Use GET for reads, POST for creates/commands, PUT for named updates, and DELETE
for removals/withdrawals. First-time creates return 201 with a resource-specific
Location; a Location is not permission or a promise of a GET route. Successful
documented replays return 200 without Location. Bodyless success uses 204.
Preserve v1 compatibility; incompatible redesign requires an explicitly
reviewed version/migration plan, not silently regenerating the snapshot.

Evidence: [controllers](../../backend/Modules/Properties/PropertiesController.cs),
[OpenAPI configuration](../../backend/Shared/ApiContract.cs), and
[contract tests](../../backend.Tests/ApiContractTests.cs).

## Pagination

Paginated collections accept one-based `page=1` and `pageSize=25` by default;
pageSize must be 1 through 100. Invalid/overflowing pagination returns 400
`invalid_pagination`. JSON envelopes contain `items`, `pageNumber`, `pageSize`,
and `total`. Total is the count after authorization and filtering, before
paging; an empty page is not evidence that access was denied.

Evidence: [Page and PageAsync](../../backend/Shared/Errors.cs) and
[SQL-backed API tests](../../backend.Tests/ApiTests.cs).

## Filters and sorting

Use field-named filters such as `buildingId` and `status`, `search` for
supported free-text search, and `sort` for supported orders. Filter authorized
rows before paging. Work orders accept `newest` (default), `oldest`, and `due`;
audit accepts `newest` (default) and `oldest`. Properties use name ordering
and support search. Fixed-order endpoints do not acquire a sort parameter.
Unsupported sort values return 400: work orders use `invalid_sort`, while
audit uses request validation errors.
Order deterministically, adding an ID tie-breaker when the primary key repeats.
Do not assume every collection exposes every filter.

Evidence: [work orders](../../backend/Modules/Maintenance/WorkOrdersController.cs),
[audit](../../backend/Modules/Communications/CommunicationsController.cs), and
[filter/paging tests](../../backend.Tests/ApiTests.cs).

## Error responses

Use RFC 9457 ProblemDetails (`application/problem+json`) through the central
handler. Binding/validation failures use 400 and field errors. Well-formed
requests violating a domain rule use 422; state conflicts/stale rowversions
use 409. Authorization/not-found failures retain their documented 401/403/404
behavior. Domain problems use stable `urn:building-operations:problem:<code>`
types; validation/framework problems need not use those domain URNs.
`traceId` correlates with the `X-Correlation-ID` response header.
Never return rejected values, raw database/parser exceptions, or stack traces.

Evidence: [startup error configuration](../../backend/Program.cs),
[central handler](../../backend/Shared/Errors.cs), and
[error contract/integration tests](../../backend.Tests/ApiTests.cs).

## ETags

**Not supported:** the application does not implement ETag, If-Match, or
If-None-Match HTTP semantics. Do not promise 304/412/428 behavior or automatic
conditional requests. Relevant writes instead accept the last returned base64
JSON `version` (SQL rowversion); a stale token returns 409. Version checking is
operation-specific, not universal to every PUT.
The internal [read cache](../adr/005-local-read-cache.md) is not an HTTP ETag contract.

Evidence: [rowversion dictionary](data-dictionary.md),
[versioned mutations](../../backend/Shared/MutationRequests.cs), and
[stale-write tests](../../backend.Tests/LifecycleTests.cs).

## Idempotency headers

**Not supported:** no general Idempotency-Key header/replay store, expiry,
or cross-endpoint idempotency guarantee exists. Sending a header is not a
substitute for the documented request fields.

Billing issuance uses building plus period identity. Equal inputs replay the
existing run; changed inputs conflict. Simulated payments require a nonempty
GUID `idempotencyKey` in JSON, scoped to the actor: equal statement/amount
inputs replay the original payment, and conflicting reuse returns 409.
Do not automatically retry arbitrary mutations because these two workflows
are retry-safe.

Evidence: [billing API](../../backend/Modules/Billing/BillingController.cs),
[M5 contract](../specs/m5-utilities-and-billing.md), and
[retry/concurrency tests](../../backend.Tests/ApiTests.cs).

## Date formats

Calendar dates use JSON strings `YYYY-MM-DD` (OpenAPI `date`, C# DateOnly).
Timestamp fields use ISO 8601 strings with an offset (OpenAPI `date-time`,
C# DateTimeOffset). Application-generated event times use UTC; do not infer
that every accepted/returned timestamp is normalized to a literal `Z`.
Calendar dates are not browser-local timestamps. Dated periods are generally
half-open `[from, until)`; operation-specific constraints remain authoritative.

Evidence: [request/entity types](../../backend/Shared/Entities.cs),
[billing request dates](../../backend/Modules/Billing/BillingController.cs),
and [storage boundary](data-dictionary.md).

## Money formats

Money is returned as JSON numbers, not localized/currency-formatted strings
or integer cents. Backend calculations use decimal arithmetic. Billing money
rounds to two decimal places, midpoint away from zero; stable largest-remainder
allocation preserves the total. Payment amounts must be positive and already
have at most two fractional places. Do not require trailing zeroes in JSON
or apply financial rounding to quantities, area, or tariff rates.
Generated .NET schemas can declare numeric-string input support as
`number | string` or `integer | string`; this is not permission to send
localized amounts or a promise that responses serialize numbers as strings.

Storage uses decimal(18,4), not a universal SQL scale-2 constraint. There is
no currency-code field or multi-currency conversion contract. UI display must
not invent a configured currency or rely on JavaScript binary arithmetic for
authoritative financial calculations.

Evidence: [calculator](../../backend/Modules/Billing/BillingCalculator.cs),
[payment validation](../../backend/Modules/Billing/BillingController.cs),
[dictionary](data-dictionary.md), and
[calculation tests](../../backend.Tests/DomainTests.cs).

## Automated maintenance and known gaps

Run from the repository root with the existing Node runtime:

```powershell
node --test scripts/api-conventions.test.mjs
node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md
```

CI checks every PR against its exact target-branch SHA, tests the checker,
and retains the report. Structural contract changes also require a same-change
edit to the conventions or an affected feature spec; an index-only edit does
not satisfy that gate. Reviewers still verify that the edit is relevant and accurate.
With no `--base`, only current-document rules run;
the output explicitly states that no compatibility comparison occurred.
Reports map the eight topics to documentation and existing evidence, list
every incomplete success response, and distinguish inventory from executed
tests. Legacy gaps are not waived or certified: the initial inspected
Preview snapshot has 57 operations with a 200 response lacking content
metadata. New gaps fail the check; existing gaps remain visible until fixed.
The checker conservatively flags declared compatibility risks, including
referenced schemas; it cannot prove all semantic compatibility or runtime
behavior. Existing generator/client drift and SQL tests remain necessary.

### Week 2 release transition (2026-12-14)

The [Week 2 promotion PR](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/335)
compares the `v0.1.0` Main commit `aab77de` with the contract at Preview
`7e038d5`. That is not a backward-compatible OpenAPI transition. The report
lists 24 removed documented `200` responses, 32 enum-domain differences,
and 32 schema type/nullability differences. The enum and type counts
overlap: the same field can appear under multiple media types.

- [BE-C02 #324](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/324)
  standardized first-time creates on `201 Created` with a `Location` header.
  Some old `200` entries were inaccurate (floors already returned `201`);
  other operations, such as granting a role, now return `201` instead of `200`.
  Existing successful replays that return `200` are unchanged.
- Logout now documents the existing bodyless `204` response. The updated
  contract specifies string enums for fields such as work-order status,
  priority, role, and billing allocation. Consumers should regenerate types
  and verify their request inputs and success handling against the new
  contract rather than assuming the old declarations still apply.

The checker recognizes only this pair: the full Week 1 commit SHA and SHA-256
fingerprints of the exact parsed Preview OpenAPI document and sorted
compatibility diagnostics (both serialized with `JSON.stringify`). It
retains all 88 diagnostics under a separate report heading. Policy failures,
new metadata gaps and missing documentation still block. Any other base,
contract or diagnostics are checked normally. Do not refresh the pins to clear
an unrelated failure; the promotion still requires independent review.

For every repository change assess API impact. When affected, update this
reference, applicable specs, backend metadata, OpenAPI/client generation,
and focused tests in the same change. Do not touch unrelated documentation
just to change its date, suppress real gaps, or auto-accept breaking changes.
