# API conventions (ARC-08)

### M7-05 work-order CSV export (2027-01-01)

`GET /api/v1/buildings/{id}/work-orders.csv` permits an enabled administrator
or a manager with a stored grant for that building. Authorization precedes
existence lookup; unauthorized callers receive `403 forbidden`, while an
authorized missing building receives `404 not_found`. Anonymous callers
receive 401. An existing empty building returns the CSV header with 200.

Success is UTF-8 `text/csv` with attachment filename `work-orders.csv` and
columns `Id,Title,Status,Priority,CreatedAt`. CRLF separates records; titles
are quoted and embedded quotes doubled. Leading whitespace is trimmed and
spreadsheet formula prefixes are apostrophe-escaped. Timestamps use the
existing round-trip format. At most 10,000 data rows are returned; 10,001
candidates produce `422 export_too_large`, without a truncated export.
Domain errors retain central ProblemDetails codes and correlation IDs.
Successful exports record actor/building/correlation metadata, not CSV bytes.

The [M7-05 contract and SQL evidence](../specs/m7-audit-and-reporting.md#m7-05-permission-aware-csv-contract-2027-01-01)
define scope and boundary verification. OpenAPI declares the existing CSV
string body and error statuses; attachment-header guarantees are not newly
declared in its metadata. Routes, columns, role grants, limit, formatting and
download UI are unchanged. The authorized missing-building 404 corrects a
previous success-shaped response. No ETag, idempotency header, retry or
concurrency behavior is added.

### PX-01 bounded list queries (2026-12-29)

The [PX-01 contract](../specs/px-01-server-list-queries.md#api-contract)
adds optional search/filter/sort parameters to units, people, meters, tariffs,
billing runs and statements. Its endpoint table specifies every parameter,
length and permitted sort; defaults and existing authorization are preserved.
These predicates and filtered totals execute in SQL before paging, with ID
tie-breakers. People retain `q` and additive management/resident grouping.
Malformed dates, lengths, sorts and enum values use safe MVC 400 validation;
reversed bounds use correlated 422 `invalid_date_range`. Calendar bounds are
inclusive; issuance timestamps use UTC midnight through exclusive next-day
midnight, without overflowing `9999-12-31`. Unknown installation dates match
only without installation bounds. Exact ISO dates/decimal search are supported,
not arbitrary concatenated-row search. No new concurrency or retry header.

GET `/api/v1/billing/filter-options` optionally accepts `buildingId` and returns
`units:[{id,number}]`, `meterUtilities:[]`, `tariffUtilities:[]`. Units derive
only from readable statements, including retained historical units. Utilities
reuse the exact meter reader query and existing tariff building-reader policy;
without a building the two utility arrays are empty. This endpoint provides
metadata, not financial rows, contacts, receipts or photos.
Tariff/run list success schemas now describe their unchanged JSON fields using
explicit response records; generated clients no longer need those two fallbacks.
Evidence: [SQL list tests](../../backend.Tests/ListQueryTests.cs).
The refreshed Preview report has 137 operations, zero failures and 33 retained
legacy success-schema gaps. Existing compatibility review pins are unchanged;
code generation and this report do not certify every legacy schema or prose.
This amendment supersedes the older client-local filtering description below.

### Statement-list dates and balances (2026-12-23)

GET `/api/v1/statements` and the nested statement in detail responses add
`issuedAt` (the billing run's original datetimeoffset) and signed `balance`
(issued total plus adjustments minus payments). Empty sums are zero; a later
credit can make balance negative. Independent correlated sums avoid payment/
adjustment join fanout. Existing scope, ordering and pagination are unchanged.
No new request fields, date-query parameters, statuses or persistence are added.
The billing UI filters the complete authorized metadata set locally, with
inclusive calendar-day bounds; issuance timestamps use UTC dates.

The generated-document review pin is refreshed only for these engineer-requested
additive response properties. Preview revision and the exact 18 previously
approved required-input/due-date diagnostics remain unchanged and visible.

### Reading-upload front-door limit (2026-12-23)

The public frontend enforces the reading POST envelope's existing 2,900,000-byte
limit before proxying, including chunked requests. It returns the same
`413 payload_too_large` ProblemDetails and correlation header as the backend.
This prevents early backend rejection from resetting a still-streaming upload.
Backend authorization, size enforcement and photo validation remain in place.
No endpoint, payload, response schema or compatibility pin changes.

## Selected M5 prerequisite contract (2026-12-22)

This dated amendment supersedes older M5 date-only/amount-only descriptions.
New meters require unitOfMeasure/installedOn; new readings require
periodFrom/periodUntil. Unknown retained metadata is nullable on reads, not
silently inferred. Midperiod installation/retirement requires split billing.
See the [implementation spec](../specs/m5-utilities-and-billing.md).

GET/PUT `/api/v1/buildings/{id}/billing-settings` returns `{dueDays,version}`.
Readers retain scoped building access; only its explicit manager can PUT.
PUT requires the 8-byte JSON rowversion; stale versions are 409 concurrent_change.
Nonnegative days must produce a valid DateOnly (422 invalid_due_days).
Billing dueDate is optional/null: default is UTC issue date plus configured days,
30 initially. Preview returns resolved dueDate and fingerprint. Issuance replays
use retained dates. Optional expenses (at most 100 named items, 120-character
name, nonnegative two-decimal amount) are allocated individually; all common
costs together are capped at 100 million. No expense-catalog CRUD is introduced.

POST `/api/v1/statements/{id}/adjustments` is exact-building-manager only.
Its amount is nonzero signed two-decimal money; reason is required, max 500;
idempotencyKey is a nonempty GUID. Exact replay is 200; creation 201;
changed reuse is 409 adjustment_retry_mismatch. Credits beyond adjusted
charges are 409 excess_credit. Original totals/lines remain immutable.
Statement detail adds ordered adjustment/payment history, adjustedTotal,
balance and dueDate; list adds adjustmentTotal. Unit projections expose
adjusted charges as total. Credits after payment remain negative balances,
not executed refunds. Overdue is still a historical processing marker.

POST `/api/v1/statements/{id}/simulated-payments` retains amount/key, positive
two-decimal validation, partial payments and 200 replay/201 creation.
Managers additionally require paymentDate, method (1-30 nonblank characters)
and reference (1-120 nonblank characters), even when also a resident.
Missing metadata is 400 payment_details_required; future dates are 422
future_payment. Resident requests omit all provider fields; supplying them is
400 provider_details_managed. The injected fake provider supplies these details
only after replay and balance checks. Manager retry equality includes trimmed
method/reference/date. Changed reuse is 409 payment_retry_mismatch;
overpayment is 409 overpayment. Reference is not a second unique identifier.
Legacy payment metadata remains null. At is the recording instant, not proof
of the historical payment date. All requests retain scoped access and safe
ProblemDetails/correlation IDs. No ETag or idempotency header is added.

The checker pins Preview `4387f3782a04c9d85108df7ab8f90b3cac0252c6`,
the exact generated document and all 18 diagnostics (12 required-input
diagnostics across JSON media types; six optional-due-date type diagnostics).
It reports the engineer-reviewed incompatibility rather than resetting the
baseline. Any changed base/document/diagnostics invalidates that review.
Conditional manager metadata is additionally enforced/tested at runtime; the
checker cannot infer role-specific request requirements from optional schema
properties. The report still identifies 35 unresolved legacy success-schema
gaps; generating these new response schemas does not resolve unrelated gaps.

The 2026-12-23 optional-photo amendment (including its explicit 413 response)
refreshes only the pinned document
fingerprint to include the optional request/list metadata and authorized binary
download. The Preview baseline and exact 18 incompatibility diagnostics above
are unchanged; regression tests still reject any changed base, required input,
security requirement, or unreviewed document.

### M2-07 scoped unit read projections (2026-12-21)

All routes below are GET under `/api/v1/buildings/{buildingId}/units/{unitId}`.
They are additive; existing list filters, ordering and JSON schemas do not change.
Each authenticates the enabled account, checks the readable building and the exact
unit/building pair, and applies the relevant domain scope before projecting,
counting or paging. Missing/wrong-scope resources return 404 `not_found`;
unauthenticated requests are 401 and private sections denied to an otherwise
valid building reader return 403 `forbidden`. Existing safe ProblemDetails and
`X-Correlation-ID` apply. There are no writes, ETags or idempotency headers.

| Suffix | Typed success body and ordering |
|---|---|
| none | `UnitDetailResponse`: number/type/area/nullable rooms, building/floor names, archived flag, nullable actual occupancy, caller-visible repair state, nullable current lease terms, and section permission booleans. No household/person/contact data, private availability reason, lease notes or raw audit payload. |
| `/work-orders` | `Page<UnitWorkOrder>`; `past=false` (default) includes nonterminal work, `past=true` includes Resolved/Closed/Cancelled; caller-authorized work only. CreatedAt descending, Id ascending. |
| `/meters` | `Page<UnitMeter>`; serial ascending then Id, including retired unit meters. Each embeds at most five readings, Date descending then Id, using the latest correction sequence. Existing `/meters/{id}/readings` pages older effective readings. |
| `/statements` | `Page<UnitStatement>`; issue timestamp descending then statement Id, with billed dates, due date, recorded total, payments and overdue flag. Membership must cover the billed period, not merely current residence or ownership. |
| `/history` | `Page<UnitHistoryRecord>`; recorded lease/ownership/occupancy periods, From descending then kind and Id. Not a complete audit event log. |
| `/occupancy-history` | `Page<UnitOccupancyPerson>`; staff-only, required `on` calendar date (`yyyy-MM-dd`, OpenAPI `date`). One person per row, ordered by display name then ID, with independent `isOccupant` and `isOwner` flags. Successful reads are `no-store`. |

The M3-05 dated roster returns 403 for callers without staff scope on a visible
unit, 404 for an inaccessible or mismatched unit, and 400 for a missing date,
an invalid `on` (`invalid_date`), or invalid pagination. A valid date with no
matching records returns an empty page, not an authorization or validation error.

### M3-08 private signed lease PDF

- `POST /api/v1/leases/{id}/document` uses session and CSRF protection and one
  multipart `file` part. A scoped manager receives `201` with metadata and
  `Location` pointing to the download. Invalid content or files over 2 MiB
  return `400 invalid_file`; the request cap is 2,200,000 bytes. Archived
  units, cancelled leases and duplicates return `409 unit_archived`,
  `lease_cancelled` or `lease_document_exists`, respectively.
- `GET /api/v1/leases/{id}/document/metadata` returns `{documentId, canUpload}`;
  `documentId` is null for an authorized lease without a file. The upload
  hint is false for archived units without changing read access; it does
  not authorize uploads. `GET /api/v1/leases/{id}/document` returns binary
  `application/pdf`, `Content-Disposition: attachment` with a generated
  filename, and `X-Content-Type-Options: nosniff`. Both reads are `no-store`
  and require the effective lease read policy. Missing and ineligible leases
  return `404`; absence of a document on an eligible lease returns `404` for
  the download only.

Collections accept `page` (default 1) and `pageSize` (default 25);
the shared 1-100 page-size validation and 400
`invalid_pagination` remain unchanged. The page displays five items per section.
Dates are date-only ISO values with exclusive period ends; issue/work timestamps
are UTC instants. Decimal money/readings remain JSON numbers. Lease currency is
nullable; statement totals have no invented currency field.

Administrator/exact-building manager may read all sections. Actual occupancy is
also available to a current own-unit resident, not neighboring building readers.
Lease terms reuse existing household-membership/lease-overlap access. Work
reuses reporter/assigned-technician/building-manager scope. Meter reads reuse
staff/current-resident-unit eligibility. Statements are readable when there are
authorized historical statements or the caller is a current resident lease party;
the latter receives an empty page before first issuance. Ownership alone grants
neither other households' lease terms nor their statements. History exposes only
readable leases, the caller's ownerships, and staff-only actual-occupancy periods.
Counts include only authorized records. Additive roles retain their existing union.

Archived identities remain readable to staff or a building reader with an
authorized historical relationship/work/statement; unassociated building readers
cannot discover archived inventory. Existing archived-write guards are unchanged.
No new shared server cache contains these projections; normal session/building/
unit-scoped workspace read caching and transport `no-store` apply.

### M2-04 archive/restore and fixed-size amendment (2026-12-21)

This amendment supersedes unused-only physical unit deletion below.
Unit responses add nullable UTC `deletedAt`. Building units GET defaults
to active rows; optional `includeArchived=true` includes retained history
identities with the same authorization, pagination and number/Id ordering.
Map and maintenance selectors always remain active-only.

Unit DELETE and floor-layout `removedUnits` archive under building/unit
locks, preserving all historical FKs. Active relationships produce
409 `unit_in_use`; uncovered historical lease billing produces
409 `unit_unbilled`. The floor batch adds optional `restoredUnits`, using
the existing `{id, layout:{x,y,width,height,version}}` shape. It restores the
original row on the requested authorized floor. Duplicate/cross-operation
IDs are 400, wrong scope 404, already-active identity 409
`unit_not_archived`, stale rowversion 409 `concurrent_change`, and final
overlap 409 `layout_overlap`; the whole transaction rolls back on failure.
Restoration is explicit, never inferred from a reused unit number.

New lease/ownership/meter assignments, repair creation, assignment and
transitions reject removed units with 409 `unit_archived` after the shared
unit lock. Historical reads remain authorized and available. Repair detail
adds boolean `unitArchived`; archived repairs cannot advertise reopening.
Annotations remain governed by their existing permissions.

Stairwell/Elevator layout writes require exactly 90 by 80 dimensions;
invalid size is 422 `layout_fixed_size`, including creates, moves,
retyping and batches. Movement and quarter-turn rotation remain valid.
The same application rule covers recognized legacy common-area labels.
ProblemDetails preserve safe messages and X-Correlation-ID/traceId.
JSON rowversions are not ETags; no new idempotency header is introduced.

Authoritative contributor reference for the current API, maintained with
[the generated OpenAPI contract](../openapi/v1.json), not independently of it.
See the [scope and verification spec](../specs/arc-08-api-conventions.md).
This records existing behavior; it does not introduce headers or a new API version.

## URI naming and versioning

### M2-04 whole-floor draft (2026-12-21)

The standard map now saves one floor draft with
`PUT /api/v1/buildings/{id}/floors/{floorId}/layout`. This additive endpoint
does not replace the individual inventory/geometry routes.
The JSON body contains `units` (`id`, geometry-only `layout` with `version`),
`features` (`id`, complete structural `layout` with `version`), `newUnits`
(`id`, `unit`), `newFeatures` (`id`, `feature`), `removedUnits` and `removedFeatures`
(`id`, `version`). Omitted collections default to empty; null collections or
entries are invalid. Require 1-500 changes total and unique nonempty IDs per
entity kind across create/update/remove. Each nested request retains its
existing bounds and required fields. New client-generated IDs cannot replace
existing rows; existing mutations require eight-byte base64 rowversions.

The API authorizes Administrator/exact-building BuildingManager, locks the
building, verifies exact floor ownership, and checks the **final** arrangement
at four-decimal precision. Swaps are allowed; positive-area overlaps are not.
Only changed objects must be clear of all surviving objects, so unrelated
legacy overlaps do not prevent repairs. One explicit transaction includes
all moves, additions, staged unit/feature removals and audit records.
Unit removals use the same history guard as inventory deletion: any lease,
lease draft (including cancelled), ownership, meter, repair or statement blocks
deletion with 409 `unit_in_use`. Building then deterministically ordered unit
locks serialize deletions with lease writers; SQL restrictive FKs remain the
backstop for other dependent writers. Deleted space can be reused in this save.
200 returns `{ units, features }` containing changed/created rows with current
versions; deleted/unchanged objects are absent. Commit invalidates the existing
shared cache once. Any failure rolls back the complete draft and its audits.
400 covers invalid requests, 403 denied writers, 404 missing/wrong-scope
objects/floors, and 409 stale versions, duplicate persisted IDs, duplicate unit
numbers or `layout_overlap`. Problems retain central safe formatting and
`X-Correlation-ID`/`traceId`. No ETag, idempotency header, cross-floor transfer,
authentication or schema change is introduced.

### M2-04 shared layout (2026-12-20)

`GET /api/v1/buildings/{id}/map` additionally returns `features`, containing
saved structural geometry for that building. Its existing caller-sensitive
occupancy/repair projection is unchanged. Authorized map readers share layout.
Following the door-removal request, supported feature kinds are Stairwell,
Elevator, Corridor and Wall. Door names and retired numeric value 2 are invalid
on create/update (400); the matching SQL constraint also rejects value 2.

`POST /api/v1/buildings/{id}/layout-features` accepts floorId, named kind,
label, x/y/width/height and quarterTurns; it returns 201 with the feature and a
GET-capable Location. GET/PUT/DELETE use
`/api/v1/buildings/{id}/layout-features/{featureId}`; PUT returns 200 with the
updated feature, DELETE returns bodyless 204. PUT/DELETE require the exact
8-byte base64 rowversion. `PUT /api/v1/buildings/{id}/units/{unitId}/layout`
accepts only geometry and version, returns 200 with the Unit and changes no
other unit fields.

All layout writes require a global Administrator grant or an explicit
BuildingManager grant for the target building. Legacy floor creation,
renaming/removal, unit creation/removal and edits to unit geometry, floor,
label or common-space identity use that same gate. Unchanged non-layout unit
attribute edits retain the existing property-editor rule. Invalid input returns
400, missing/wrong-scope resources 404, unauthorized writes 403, stale versions
409 and deleting a floor containing features 409. Even no-op updates check
rowversion. Audit and cache invalidation occur through the existing committed
change transaction; failures do not publish partial geometry.

Overlap clarification (2026-12-20): units, common areas and every structural
kind must not intersect with positive area on the same floor. Edge/corner
contact is valid. Creates, geometry-only updates, structural updates and
legacy unit geometry/floor changes return correlated 409 `layout_overlap`
without writing geometry. Coordinates/dimensions are rounded to the existing
SQL scale of four decimal places before comparison and persistence.
Legacy metadata-only unit edits do not force repair of old overlaps.
Every geometry writer takes the existing building `UPDLOCK, HOLDLOCK`
inside an explicit transaction before reading/checking/writing; legacy unit
edits acquire this before their unit lock. Commit uses Changes so audit and
cache invalidation retain their existing post-commit behavior. This serializes
same-building writers across API instances, including empty-floor inserts
and opposite-direction floor moves. It is an application rule, not a new SQL
constraint or migration, and does not repair retained layouts automatically.
No request/response schema or generated-client change is needed.

Application resources use `/api/v1`, lowercase kebab-case path segments,
plural collections, GUID identifiers, and nesting where the parent defines
scope. Named projections/commands such as `/dashboard`, `/audit`,
`/billing-runs/preview`, and authentication routes are intentional exceptions
to plural collections, not a second naming system. `/health/live` and
`/health/ready` are unversioned infrastructure endpoints. `/health/live`
returns `{ "status": "live" }` with `Cache-Control: no-store`; CI-published
images include the opaque `X-Backend-Build` header. The public frontend adds
its own `X-Frontend-Build` header when proxying liveness. Neither header is
an ETag, a credential, or a substitute for SQL readiness. CSV exports retain
their documented `.csv` suffix, for example `/buildings/{id}/work-orders.csv`.

Use GET for reads, POST for creates/commands, PUT for named updates, and DELETE
for removals/withdrawals. First-time creates return 201 with a resource-specific
Location; a Location is not permission or a promise of a GET route. Successful
documented replays return 200 without Location. Bodyless success uses 204.
Preserve v1 compatibility; incompatible redesign requires an explicitly
reviewed version/migration plan, not silently regenerating the snapshot.

M3 draft leases use a separate building-scoped collection
(`/buildings/{buildingId}/lease-drafts`). The list supports `page` and
`pageSize`. Creation returns `201` with the draft detail URI in `Location`.
`POST /buildings/{buildingId}/lease-drafts/{id}/activate` returns `201` with
the effective lease and the canonical lease URI in `Location`. A conflicting
interval returns `409 lease_overlap`; repeating a successful activation
returns `404` for the consumed draft. The existing v1 lease-create and move-in
operations still create effective leases immediately.
Draft creation normalizes monthly rent to the SQL scale of four fractional
digits, rounding midpoint values away from zero before recording or returning
the amount. Activation uses that stored amount unchanged. This does not change
the money contract of the legacy creation or billing APIs.

Draft, linked renewal, direct lease, and move-in creation accept optional `terms` with a
three-letter `currency` label, optional nonnegative `deposit`, and optional
manager `notes` (up to 1,000 characters). Currency is normalized to uppercase;
the format check is not an authoritative currency list. Deposit uses the
lease currency and is rounded to four fractional digits, midpoint away from
zero. Null means not recorded; zero is an explicit zero deposit. Missing
terms preserve v1 compatibility and never infer a currency.

Draft reads expose the terms to managers. Building lease reads expose the
notes only to scoped managers, and unit lease reads expose currency and
deposit to authorized readers without notes. Activation carries the terms
forward; the v1 date/rent amendment preserves them. These are contractual
terms, not statement or payment currency, collections, or refunds.

`POST /buildings/{buildingId}/leases/{id}/renewal-drafts` creates a draft
(`201` with `Location`) with its own terms and the source's unit and household.
Optional `continueMemberships` defaults to false. When true, activation
can add renewal-bounded periods for eligible members whose recorded
membership ends at the source boundary; it never replaces existing periods.
`previousLeaseId` is retained across activation. A cancelled source returns
`409 renewal_source_cancelled`; starts before the source end return
`422 invalid_renewal_start`. Activation rechecks the source
(`409 renewal_source_changed`) and competing reservations (`409 lease_overlap`).

`POST /buildings/{buildingId}/lease-drafts/{id}/cancel` returns `204`.
`cancelledAt` is the UTC transition timestamp; a repeat or activation of that
draft returns `409 lease_draft_cancelled`. A consumed draft returns `404`.

`POST /leases/{id}/terminate` accepts `effectiveOn`, `reason`, and `version`.
It returns `200` with the effective and original end dates, reason and updated
version. Invalid dates return `422 invalid_termination_date`; stale writes,
issued periods and incompatible occupancy return `409`. Lease lists include
the nullable original end and expose the reason to scoped managers only.
Recording or updating occupancy on a terminated lease requires an end date
within the shortened lease period; an omitted or null end returns
`409 invalid_occupancy`. Open-ended occupancy remains valid on an otherwise
eligible non-terminated lease.

Lease history responses include nullable UTC `endedAt`, the recorded worker
transition time, not the contractual end date. A date-expired lease may still
have `endedAt: null` until the worker processes it. The legacy lease amendment
returns the amended lease (`200`) or ProblemDetails (`409`) for conflicts,
including `lease_ended` and `lease_terminated`; linked renewal
remains available under its existing checks.

**M3-06 reminder recipients (2026-12-17):** the existing caller-owned inbox
also receives `lease.expiring` for enabled, non-deleted tenants with the
building's Resident role and membership overlapping the remaining lease
period, including upcoming tenants. Existing manager/admin recipients remain.
Only non-cancelled, not-yet-ended leases with
`today UTC < Until <= today UTC + 30 days` qualify. The outbox deduplicates
per lease/account, including dual-role recipients and end-date amendments.
`GET /leases/{id}` resolves the reminder's lease independently of the current
workspace building, returning only `id`, `buildingId`, `unitNumber`, `from`,
and `until` (the exclusive end). The read uses the same building staff or
household membership authorization as unit lease history; missing and
out-of-scope leases both return `404`. The existing inbox wire shape is unchanged.
`GET /auth/microsoft` accepts an optional `leaseId` return hint only with
`next=residents` and a valid GUID. The existing optional `unit` hint remains
available only with `next=map` and a valid GUID, returning to `/map/{unit}`.
Hints for other destinations are ignored, including when both are supplied.
Neither hint grants resource access; the destination still requires its
normal authorization.
No email/SMS or account provisioning is implied.

Evidence: [controllers](../../backend/Modules/Properties/PropertiesController.cs),
[OpenAPI configuration](../../backend/Shared/ApiContract.cs), and
[contract tests](../../backend.Tests/ApiContractTests.cs).

## M2-02 availability and map projection (2026-12-15)

The named singleton `/api/v1/buildings/{id}/units/{unitId}/availability`
uses GET for a staff read and PUT for a scoped BuildingManager update.
Both return 200 `UnitAvailability` with unitId, isUnavailable, private reason
and base64 version. PUT requires an eight-byte decoded version even for no-op
updates; stale writes return 409 `stale_version`. Binding/length failures are
400; blank/mismatched reason-state combinations are 422 `invalid_availability`.
Nested unit IDs must belong to the requested building; denied roles return 403
and an unknown/mismatched unit returns 404 after authorization.
JSON rowversion is not ETag/If-Match or an idempotency-key contract.

Map responses add `unitStatuses`: unitId, nullable Occupied/Vacant occupancy
and Normal/OpenIssue/UnderMaintenance/Unavailable operationalState.
Common-area and nonstaff occupancy are null. Existing legacy ID arrays remain;
their values now follow actual occupancy and exclude inactive Resolved work.
Statuses remain uncached, caller-scoped reads. Availability reasons never
appear in map geometry or ordinary unit-list responses.

## Repair-management amendment (2026-12-15)

`POST /work-orders/{id}/transitions` and `PUT /work-orders/{id}/priority`
declare 200 `WorkOrder` responses and require explicit, non-null, defined
status/priority plus an eight-byte decoded version. Missing/null/invalid
fields are 400; same-status and stale updates are 409. Authorization and
visibility remain server-side.

Only an exact building-scoped BuildingManager may bypass transition ordering
and the reporter reopen window, or edit terminal priority. Administrator-only
rights do not imply this override. Assigned requires an enabled, same-building
technician. Other actors keep the existing lifecycle.

Status updates atomically append history, semantic audit and a reporter
notification. Entering Resolved sets resolution/deadline; leaving it clears the
deadline and, except for Closed, resolution. Priority does not change status;
a resolved deadline remains relative to the existing resolution instant.
No database migration or idempotency-key contract is added.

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

### Authentication and frontend boundaries (SEC-11, 2026-12-14)

Microsoft callback failures retain 401, a generic recovery message and `no-store`,
but now use `microsoft_sign_in_failed` ProblemDetails and the same `traceId` /
`X-Correlation-ID` as the API and failure audit. Provider diagnostics, codes and
tokens are not returned. As with the API exception handler, an incompatible
`Accept` header leaves the mapped status and correlation header without a body.

Errors generated by the frontend itself use `application/problem+json`,
`type: about:blank`, the HTTP reason phrase as `title`, a safe `detail`, and a
fresh server-generated `traceId` matching `X-Correlation-ID`. This covers
unavailable backend/Next.js upstreams (502), invalid public runtime configuration
(500), and local front-door or unknown-surface errors. Incoming correlation
headers are not trusted as IDs for locally generated failures. HEAD responses
remain bodyless. These responses use `Cache-Control: no-store`.

Frontend failure logs contain the boundary, correlation ID, a fixed exception
classification and an allow-listed transport code, not exception objects,
messages, arbitrary codes, request bodies, URLs, credentials or file contents.
The existing API/database sanitized diagnostics remain unchanged.

Forward an upstream response's status, body, ProblemDetails media type and
correlation unchanged; do not wrap it in a second problem. A transfer failing
after headers are sent cannot be replaced with a new problem: terminate the
stream and log the available upstream correlation instead.

The callback is handled by authentication middleware, not a new MVC operation.
Frontend-generated problems likewise add no backend operation or success schema.

### Security-event evidence (SEC-10, 2026-12-18)

Permission denials on previously unannotated operations now append
`access.denied`/`OperationAttempt` audit data; annotated failures retain their
existing action. Failure JSON includes only the developer-defined route
template, never actual paths, queries, submitted identities or bodies.
The existing audit JSON/action fields are extensible: no endpoint, typed
response field, error status/code or header changes. Failed sign-ins and
permission denials emit safe operational metadata; role success logs follow
commit. See [capture and logging limits](audit-capture.md#sec-10-security-event-coverage-2026-12-18).
No ETag or idempotency-header support is introduced.
The OpenAPI snapshot and generated client types therefore remain unchanged.
See the [identity spec](../specs/m1-identity-and-sessions.md) and
[frontend hosting guide](../../frontend/README.md).

### HTTPS transport headers (SEC-06)

The public frontend sets HSTS for verified App Service HTTPS Only hosting;
it does not adopt an upstream's HSTS policy for its own origin. Outside
Development, the API sets HSTS on HTTPS requests, including handled exception
responses. The API also sends
`X-Content-Type-Options: nosniff` and `Referrer-Policy: no-referrer`. The
frontend's nonce CSP applies to HTML documents, not the JSON API.
These are middleware/ingress policies, not operation-specific headers
consumed by the generated client. Routes, business response schemas,
status codes and authentication/CSRF contracts are unchanged.
See the [hosted checks](../operations/app-service-delivery.md#sec-06-transport-and-header-checks).

### CSRF and browser origins (SEC-05, 2026-12-15)

Unsafe requests require the existing antiforgery token. If an unsafe request
includes `Origin`, the backend requires an exact match to `Cors:Origins`; a
nonmatching origin receives the existing 400 `invalid_csrf` ProblemDetails.
Requests without `Origin` still require antiforgery validation. CORS uses the
same configured allowlist and does not grant credentials. The middleware adds
no route or response schema, so the OpenAPI snapshot and generated types remain
unchanged. See [LocalAuthTests](../../backend.Tests/LocalAuthTests.cs) and the
[SEC-05 identity-spec update](../specs/m1-identity-and-sessions.md).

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

### M5-02 explicit reading periods (2026-12-22)

`POST /meters/{id}/readings` requires `periodFrom` and `periodUntil`
(`YYYY-MM-DD`) alongside date and value. The closing reading must satisfy
`periodFrom < date <= periodUntil`; the period must span 1–366 days.
Missing fields return correlated 400 validation errors; invalid bounds return
422 `invalid_reading_period`. Overlaps return 409 `reading_period_exists`,
including different dates in the same period or a legacy reading within the
requested closing window. Adjacent windows remain allowed. Existing future,
monotonic, retirement and issued-boundary guards remain; correction appends
do not create a second reading. No new retry header is added.
Reading responses expose nullable period dates for retained unknown history.
Both resident and manager submissions serialize under the building lock, with
scope checked again against the reloaded meter before insertion.

#### Optional reading photos (2026-12-23)

The same JSON POST accepts optional `photo`, a base64 string representing PNG
or JPEG bytes, at most 2 MiB decoded. Omitted/null means no photo; empty is
invalid. A 2,900,000-byte request-body limit bounds base64 overhead; larger
requests return correlated 413 `payload_too_large` with a safe generic detail,
not the server's exception message. Invalid
base64 or annotation validation returns correlated 400 validation errors;
invalid signature/container boundaries return correlated 400 `invalid_photo`.
The original reading and photo commit together; domain/duplicate-period errors
leave neither partial photo nor reading. No separate upload or replacement API.

`GET /meters/{id}/readings` adds nullable `photoContentType` only.
`GET /meters/{id}/readings/{readingId}/photo` returns binary PNG/JPEG as an
attachment, with a generated GUID filename, `Cache-Control: no-store` and
`X-Content-Type-Options: nosniff`. It reuses meter-reader authorization (401
unauthenticated, 403 forbidden), then requires the exact reading/meter pair
and photo (404 absent/mismatched). Creation/list responses never serialize
photo bytes. Existing pagination, JSON dates, lock ordering, CSRF, audit
allowlist and API authorization remain unchanged. No ETag or retry header.

### M5-01 meter installation and measurement details (2026-12-22)

`POST /api/v1/meters` now requires `unitOfMeasure` (nonblank, max 20)
and `installedOn` (`YYYY-MM-DD`). Missing/blank/oversized values return the
existing correlated 400 validation response. Future installation returns
422 `future_installation`. This is an intentional request change; older
create callers must supply the actual values.

`PUT /meters/{id}` keeps its eight-byte JSON `version`. The two new details
may be omitted together for compatibility; existing values are preserved.
Supplying only one returns 400 `incomplete_meter_details`. Installation
after retirement returns 422 `invalid_meter_dates`; installation after
recorded readings or changing a known measurement unit after readings
returns 409 `meter_history`. Stale edits remain 409 `concurrent_change`.
New assignments to archived units retain 409 `unit_archived` from the
shared unit guard; no unit is reactivated by meter management.

Meter list/create/update expose `MeterResponse`, including nullable legacy
`unitOfMeasure`/`installedOn` and the existing fields; the list keeps its
page envelope and order by SerialNumber then Id. Existing scopes do not
change. A reading before known installation returns correlated 422
`reading_before_installation`, without inserting reading/audit/outbox rows.
Retirement, historical reads, serial uniqueness and issued-history guards
remain in effect. No ETag or retry header is introduced.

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

### M1-03 person contracts (2026-12-14)

Selected-contact follow-up (2026-12-15): admin `GET /people` preserves contact
fields and adds directory relationship flags and an optional account summary.
Optional `group` and bounded `q` are applied server-side before stable
DisplayName/Id pagination; invalid group values use validation ProblemDetails.
Admin `GET /people/{id}` declares the same projection and returns 404 for a
missing contact. These read-only projections do not change schema, role scope,
membership dates or write/concurrency contracts. See the
[directory rules](../specs/m1-identity-and-sessions.md#m1-03-selected-contact-administration-2026-12-15).

Person creation and atomic move-in require email and phone. Create/update
responses and building people lists declare `PersonCreatedResponse` (Id,
DisplayName, Email, Phone, Version). The global directory preserves those fields
and adds the read-only projection above; paged lists retain their normal envelope.
New administrator-only `PUT /api/v1/people/{id}`
and existing manager-scoped `PUT /api/v1/buildings/{buildingId}/people/{id}`
require an 8-byte JSON Version. Both check unchanged writes as well as
changed writes; stale tokens use `409 concurrent_change`. Contact validation
uses `400` field errors without echoing rejected values. This is an intentional
request-contract change approved for M1-03, not a backwards-compatible optional
field addition. Header concurrency/idempotency behavior is unchanged.
Account creation now detects existing person/account or ObjectId mappings with
`409 account_exists` / `identity_in_use`; concurrent unique-index conflicts
still use `409 duplicate`. Contact fields never change those keys.

Deletion follow-up (2026-12-15): administrator `DELETE /people/{id}` takes the
existing `VersionRequest` JSON body (required exact 8-byte Version); success is
bodyless 204. It logically deletes via `People.DeletedAt`, disables any account,
revokes its sessions and records audit in one transaction while preserving
linked history. Deletion and Entra/local account provisioning or resident
invitation serialize on the same contact-row update lock held until commit:
provisioning that wins is subsequently disabled by deletion; deletion that wins
causes provisioning to reject the target. Self-deletion returns `409 self_delete`; stale person/account
versions roll back with `409 concurrent_change`. Missing/already-deleted targets
return 404; invalid bodies use 400 validation ProblemDetails; nonadministrators
receive 403. Active people, account, resident and technician lists omit deleted
contacts; historical membership, ownership, repair and financial reads keep
their names and links. Contact detail/update/provisioning/invitation returns
404 for a deleted target; scoped relationship creation retains its 403
out-of-scope contract. Account status cannot reactivate it (`409 contact_deleted`).
These logical-deletion rules are application enforcement, not a cascading SQL
delete or a tenancy-end operation. Existing pagination envelopes and limits
remain unchanged; the contact UI consumes all matching batches with no paging UI.
OpenAPI and generated client include the new DELETE method without adding ETags.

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

### SEC-13 self-service contact details

`GET /api/v1/me/profile?expectedAccountId=<uuid>` is a session-authenticated,
account-scoped read. The required query value is a precondition: the server
compares it with the authenticated account and never uses it to select another
person. A missing or malformed value returns 400 for an authenticated request.
A successful response contains
only `displayName`, `email` and `phone`, with `Cache-Control` including `no-store`.
Anonymous requests are denied with 401; an authenticated caller without an
enabled account and active contact, or with a mismatched account, is denied
with 403 (`forbidden`). OpenAPI declares the 400 validation problem, 401/403
ProblemDetails and the success cache header.
Existing session validation may reject a revoked or disabled account's cookie
before the action. `/me`, contact administration and mutations are unchanged.
See the [identity spec](../specs/m1-identity-and-sessions.md#sec-13-contact-self-access)
and [OpenAPI](../openapi/v1.json).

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

### M1-03 required-contact transition (2026-12-15)

The engineer explicitly required email and phone on every contact, then
authorized PR #340 and its CI remediation. The
[M1-03 specification](../specs/m1-identity-and-sessions.md#m1-03-person-contact-extension-2026-12-14)
records this deliberate input change, including the version token for existing
building-person edits. It is not backward compatible: old callers missing
email/phone or the edit version now receive validation errors.

The existing reviewed-transition mechanism recognizes only target commit
`1598640e81ad795a824719251175946ed148a1aa`, parsed contract SHA-256
`29ebd49cd9c61e71420eab1775e775d4daf144533f1e3f23b43b536590ded17d`,
and sorted diagnostics SHA-256
`a05ead23556f76edee3dbe76a7f00934bcaf03c1157f49c04bc16c004f3400a3`.
The hashes use `JSON.stringify`, as above. All 27 diagnostics (including
the repeated media types) remain visible under an explicitly incompatible
M1-03 report heading. No baseline is reset, no workflow step is skipped,
and no other input, response, security, policy, or metadata change is accepted
by this record. A different target, document or diagnostic set fails closed.
Independent review of the change and its rollout remains required.

Rollout: apply the contact migrations before deploying the matching API and
frontend. Update every create caller to send genuine email and phone, and
every building-person edit caller to read the current contact and send its
Version. This demo's migration/seed uses only synthetic legacy backfill;
real data requires the reviewed remediation plan described in
[migrations and seed](migrations-and-seed.md). Do not fill real missing
contacts with fabricated values. Regenerate consumer types, verify required
fields and stale-edit handling, then deploy API/frontend together. Prefer
a forward fix; a database downgrade discards new contact/deletion metadata.

### Week 3 release transition (2026-12-21)

For [release PR #362](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/362),
the maintainer approved a separate exact transition record while preserving
the required contact/version inputs and all 27 diagnostics above. Main
`d6d2cd42d320769a2423d2a514f62be58f082e39` has the same parsed OpenAPI
baseline as the original M1-03 target. Preview
`b58ed9a8b3ca8b3a314b2ceeba3209e09b3a9a41` includes subsequent additions,
but its incompatibility diagnostics are exactly the same 27 M1-03 differences.

The additional record pins that full Main SHA, parsed release contract SHA-256
`5c32450225a4cc68a13c95e66b5103c6a58974c0c1cbb2caf50c248515edc48d`
and sorted diagnostics SHA-256
`a05ead23556f76edee3dbe76a7f00934bcaf03c1157f49c04bc16c004f3400a3`,
using the same `JSON.stringify` serialization. It does not replace either
historical record or change the workflow's actual-target comparison.
Another baseline, any document change or any additional diagnostic cannot
reuse it. Policy failures, new metadata gaps and missing documentation still
block. All 27 incompatible differences and 39 unresolved success-metadata gaps
remain in the release report; the gap inventory is not proof of completeness.

This records a deliberately incompatible rollout, not release acceptance.
The M1-03 consumer/data migration and independent release review above remain
required. Runtime routes, validation, errors, authorization, OpenAPI/client
artifacts and supported headers do not change in this remediation.

For every repository change assess API impact. When affected, update this
reference, applicable specs, backend metadata, OpenAPI/client generation,
and focused tests in the same change. Do not touch unrelated documentation
just to change its date, suppress real gaps, or auto-accept breaking changes.
