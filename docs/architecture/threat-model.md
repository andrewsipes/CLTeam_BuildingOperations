# Building Operations threat model (SEC-01)

## PX-03 request-validation follow-up (2026-12-30; T1, I2, E1)

Shared forms use the API's public message policy for local feedback. Browser
checks can be bypassed; MVC, domain rules, resource authorization and file
inspection remain authoritative at B2. The generated dictionary contains
only safe rule templates and declared bounds, never submitted values.
Full field paths preserve nested indexes and unmatched errors remain visible.
Drafts/files remain in the mounted form, without new storage, logging,
transmission destinations or trust boundaries. Existing safe 400 correlation
and 409/422 semantics remain covered by
[focused API tests](../../backend.Tests/RequestValidationTests.cs) and
[shared-form tests](../../frontend/src/form-validation.test.tsx).
These sources require fresh execution evidence; they do not prove hosted flows.
T1/I2 residual risks and backend/frontend/operations ownership remain unchanged.

## PX-01 scoped list and metadata amendment (2026-12-29)

For T1/I1/I2/D2 on the existing browser/API/SQL flow, list filters remain
parameterized EF queries after stored-grant/relationship scope; dropdowns and
search text never grant access. The new billing filter endpoint derives units
from authorized historical statements and utilities from the same readable
meter query/existing tariff policy. It exposes no balances, contact details,
receipts or photo bytes. SQL tests cover resident, technician, foreign manager
and manager metadata isolation, filtered totals and safe correlated errors.
Client query/scope identities reject stale responses; account/building changes
discard rows/options, while same-query revision refresh retains rows for focus.

Row responses are capped at 100; length/sort/date validation limits accepted
input, not query CPU. Optional substring/aggregate sorts and distinct metadata
can still scan large authorized datasets. Backend/database owners retain this
D2 performance risk pending representative plan/workload measurements; metadata
is intentionally not a financial-row download. Existing cache authentication,
no-token-storage, transport, write authority, secrets and deployment boundaries
are unchanged. These focused checks do not certify every endpoint or hosted
ingress, or alter the stable threat IDs/residual-risk owners below.

## Billing navigation follow-up (2026-12-23)

The billing-only toolbar, filters and minimized preview remain inside the
existing authenticated client boundary. Collections fetch only the existing
authorized metadata pages; local search/filter state is not an authorization
control and never expands API scope. Statement detail and photos remain
on-demand scoped requests. No credentials, attachments, financial drafts or
filter text enter browser storage, logs or a new destination. Preview/issue
fingerprints, explicit confirmation, duplicate-click/pending guards and backend
immutability remain authoritative for financial integrity. No permission or
SQL schema change is introduced. Production-local stress testing also led to
enforcing the existing 2,900,000-byte reading-request envelope at the public
front door for known-length and chunked bodies, before proxying. Accepted
bodies use bounded memory; backend authorization and decoded-photo validation
remain authoritative. Fresh internal Next connections prevent stale-socket
reuse without automatically replaying writes. Existing financial and photo
content residual risks below remain unchanged.

The later date/balance-list follow-up adds only the authorized statement's
original issue timestamp and derived signed balance to its existing projection.
Independent payment/adjustment aggregates preserve financial integrity without
exposing receipt metadata or photo bytes. Local date filters do not broaden
access or introduce stored search data. No new destination, schema, credential,
write authority or external payment interaction is introduced.

## M5-02 optional reading photos (2026-12-23)

This supersedes the earlier period-only statement that no upload is introduced.
The new bounded JSON photo crosses the existing authenticated browser/API/SQL
boundary. The API checks meter write scope before content inspection and again
after the building lock, then saves reading/photo/audit/outbox atomically.
Binary fields are excluded from JSON entity responses and the existing explicit
audit allowlist; list projections select media type without loading photo bytes.
Both metadata and bytes are append-only under the existing reading guards.

Mitigations for the existing upload/content and scoped-disclosure threats:
2 MiB decoded limit, 2,900,000-byte request limit with safe correlated 413
`payload_too_large` rejection, PNG/JPEG signature and container
boundary checks, SQL paired-field/type/size CHECK, no supplied filename persisted,
GUID download names, no web-root/public URL, exact meter/reading matching, current
reader scope on every download, attachment disposition, no-store and nosniff.
Browser file filters are usability only, not a validation boundary.

Residual risk remains with backend/database owners and SEC-07 #137: signature/
boundary checks are not a full image decode, malware scan, image re-encoding or
EXIF removal. Photos can contain personal details or metadata; the form warns
against them. No new codec dependency or third-party processing is introduced.
M3-08 (I1/I2/T3/D2) adds a bounded PDF attachment for effective leases.
Upload requires a scoped manager and CSRF; metadata and binary download
recheck the existing M3-07 lease read scope. Private SQL keeps original
bytes and no client filename; the API sends the PDF as an attachment with a
generated filename, `no-store` and `nosniff`. Audit captures only the author,
time and relationship. A unique lease link, append-only SQL trigger and
file/request limits bound overwrites and per-lease storage. Content checks
reject non-PDF or truncated envelopes but are not a full parser, malware
scan or proof that active PDF content is absent. No browser inline preview
or signature verification is provided. The backend/SEC-07 owner retains
file-safety and capacity risk; the privacy owner retains retention and
authorized-copy risk. Real resident files are out of scope.

This bounded M5-02 implementation does not complete the cross-module SEC-07
task or claim hosted ingress verification or accepted residual risk.

## Selected M5 financial controls (2026-12-22)

Incremental A4/scoped-access assessment: only the exact building manager can
change payment terms or add reasoned credits; administrator reads do not grant
these writes. JSON rowversion protects settings. Issued content remains fixed;
append-only adjustment rows retain authenticated actor/time and full retry
identity. Actor-then-statement locks serialize credits with payments; adjusted
charges cannot become negative, but credits after payment remain visible as
credit owed without executing a refund. Dashboard/cache and overdue paths
derive the same adjusted amounts. Independent SQL aggregates prevent fanout.

Managers must supply payment date/method/reference. Residents cannot spoof
provider fields; the injected fake provider makes no external call and needs
no payment credentials. Scoped statement history exposes these bounded fields
only to existing authorized readers. Reference and adjustment Reason can
contain sensitive free text, so application audit redacts them; the new SQL
adjustment trigger also redacts Reason and validates attribution. Legacy
payment audit triggers remain unchanged and do not capture new receipt fields.
No new network destination, credential store or real-money authority exists.
Direct privileged SQL can bypass aggregate/scope checks; schema constraints
and append-only triggers are not a complete authorization boundary. Existing
database/application owners retain that risk and rollout responsibility.
This is not a full security re-audit, hosted verification or accepted residual risk.

**ARC-02 payment boundary assessment (2026-12-28):** orchestration now uses
application ports implemented by the existing scoped-access/SQL controls.
These are logical components inside the same process, not new trust
boundaries. Scope/manager precedence, provider-managed resident metadata,
account-then-statement locking, atomic success audit/outbox and redaction
remain unchanged. The fake provider still has no credentials, network or
real-money authority. New regression coverage exercises provider and SQL
save failures, rollback and separately correlated failure audit; this does
not establish hosted/provider resilience or broaden the controls above.
Existing risk owners and privileged-SQL limitations remain unchanged.
See [the scoped design and evidence](../specs/arc-02-payment-boundaries.md).

### M5-02 reading periods

M5-02 extends the same financial-history integrity control with required
closing-period metadata, SQL exact-period uniqueness and API overlap checks
serialized by building. Resident scope is revalidated after the meter reload;
concurrent manager reassignment cannot reuse the stale pre-lock unit identity.
No photo upload, external service, PII field or new trust boundary is introduced.
Privileged SQL overlap writes remain a residual risk governed by the existing
least-privilege database/application boundary; the unique index is not claimed
as a SQL exclusion constraint for all interval shapes.

### M5-01 meter metadata

Meter installation/measurement details stay in the existing scoped billing
flow. Exact-building managers write; administrator read access does not imply
financial-write access. Resident reading access still requires the current
eligible unit, and shared meters remain manager-owned. Building/unit locks
and rowversion protect edits; checks use the meter reloaded after the building
lock. Existing readings prohibit changing a known measurement unit or moving
installation past a reading. SQL additionally enforces paired metadata and
retirement date order. No new personal data, secret, external destination,
upload surface, identity or trust boundary is introduced.
The A4 financial-history integrity and existing scoped-access threats and
residual-risk owners remain applicable. Direct privileged SQL writers can
still bypass cross-row application checks; no full security acceptance or
hosted deployment verification is claimed.

## DB-C06 SQL reconciliation amendment (2026-12-22)

Incremental I1/E1/R1/D2 assessment, not new risk acceptance: the
[statement-balance view and inline functions](programmable-data-objects.md)
add read projections over existing financial tables, without API routes,
contacts, external destinations, credentials or grants. Building equality
filters are not authorization or SQL row-level isolation; the view and current
runtime table SELECT grants remain broad. Future API consumers must retain
stored-role/relationship checks. Existing runtime CRUD/DBA residual risks and
backend/database/operations owners are unchanged; DB-C09 remains separate.
Read-only use does not grant schema authority or replace table protections.
The real provisioned-runtime test verifies SELECT works under existing grants
while its existing schema/history denials remain tested.

The existing payment audit trigger is reused, not duplicated. Multi-row writes
produce per-payment records and rollback removes both writes and audit rows.
No new claim is made for durable evidence of rejected external SQL writes.
The view uses live payment sums and an explicit due-date evaluation parameter,
not a historical accounting reconstruction or a serialized payment decision.
Unbounded direct SQL reads still need operator-chosen predicates, row limits and
capacity review (D2); no production-scale performance or new query resource
governor is asserted. Disposable SQL migration/financial tests are local
evidence, not hosted rollout authorization or human approval of this model.

## M2-04 retained-history lifecycle amendment (2026-12-21)

Incremental review, not acceptance of unrelated residual risks: removing
a unit now retains its original identity and existing personal/financial
history, under existing building/history permissions. Active-view filtering
does not replace authorization. Explicit restore requires the same scoped
property-editor permission, original ID, current rowversion and final-state
overlap checks. A same-number new unit never inherits another record's history.
Archive/restore, lease/ownership/meter writes and work creation/assignment/
transitions serialize on the same SQL unit lock, preventing a stale tab
from creating new operational work on an archived unit. Current relationships
and uncovered billing prevent archive rather than orphaning active records.
Historical annotations keep existing permissions; no claim of an immutable
audit store or data-erasure workflow is made. Automated lifecycle and migration
tests cover original-ID restoration, forbidden writes, scope, stale versions,
atomic rollback and unsafe size-backfill rejection. Retention/erasure policy
remains with the maintainer; this feature performs no history purge.

- Requirement: [SEC-01 #134](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/134),
  capstone v1.4 section 8.
- Version: **0.4, 2026-12-18; SEC-10 security-event coverage for human review**, not accepted residual risk.
- Source reviewed: Preview
  [`1598640`](https://github.com/andrewsipes/CLTeam_BuildingOperations/commit/1598640e81ad795a824719251175946ed148a1aa).
  Main was checked at
  [`d6d2cd4`](https://github.com/andrewsipes/CLTeam_BuildingOperations/commit/d6d2cd42d320769a2423d2a514f62be58f082e39);
  it does not yet include Preview's SEC-11 merge.
- Scope: implemented M1-M7 application, local Compose, initialization, worker,
  and image-publication boundaries. Hosted configurations are conditional,
  not claims about resources inspected or deployed by this review.
- Incremental SEC-08 review: refreshed Preview
  [`10717ae`](https://github.com/andrewsipes/CLTeam_BuildingOperations/commit/10717ae57089e59280012ea31f0b972081685723).
  The original source baseline and historical test evidence above/below remain
  pinned, not rewritten as a full security re-audit of subsequent identity,
  lease-draft or UI changes. This update changes the I3/E2 secret-handling and
  delivery mitigations/evidence; their residual-risk owners remain unchanged.

## 1. Method and acceptance boundary

### M2-04 atomic floor-draft control update (2026-12-21)

Toolbar follow-up adds confirmed, staged deletion of unused units only. The API
reuses the inventory history guard, rowversion check and exact floor/building
scope; the whole draft and audits roll back on rejection. Building/unit locks
serialize lease-related deletion races, with restrictive FKs protecting other
references. Cancel performs no write. Tooltip presentation separates occupancy
and maintenance without adding data or bypassing caller-filtered map responses.
Existing threat IDs and residual-risk ownership remain unchanged.

The new floor batch endpoint extends the existing layout write flow, not
its authority. Existing cookie/CSRF controls, Administrator/exact-building
BuildingManager checks, central safe errors and scoped map reads still apply.
Route floor ownership and every referenced row are verified under the building
lock. Client IDs are untrusted: reject empty/duplicate IDs, reject creation
over an existing ID, and require versions on updates/removals. Nested geometry
and metadata use existing validation; reject null entries/collections and cap
the entire request at 500 changes. One transaction validates final placement,
checks rowversions and rolls back changes/audits together. Only committed
changes invalidate cached geometry. Pending controls are UX protection, never
authorization. No new trust boundary, secret, personal-data field, tenant
connection, external destination or persistent store is introduced.
The existing layout threats and residual-risk owners remain applicable:
direct privileged SQL writers can bypass application overlap checks; existing
legacy overlaps are retained rather than silently modified. Focused SQL
regressions cover denied/scoped writes, stale rollback, races and atomic swaps;
browser tests cover local draft versus persisted map behavior. This is bounded
control maintenance, not a claim of a new full security review or accepted risk.

### M2-04 shared layout control update (2026-12-20)

In-map unit creation clarification (2026-12-20): the frontend exposes the
existing unit-creation capability inside Edit floor layout and corrects
administrator visibility of Properties creation forms. Creation still uses
the existing building-scoped, CSRF-protected inventory endpoint and backend
property-editor authorization. Draft changes do not write data. No new
endpoint, identity, data store or privilege is introduced; manager-only
availability controls remain separate.

Structural geometry is building-scoped data, not a per-account preference.
The subsequent door-removal migration targets only retired Kind 2 features,
with no unit/lease cascade or wider data deletion. Retired kinds are rejected
by both API validation and the SQL constraint; surviving IDs are not renumbered.
The API requires a global Administrator grant or the exact building's explicit
BuildingManager grant for new feature writes, geometry-only unit writes and
legacy layout mutations, per the final permission clarification. Other
manager-only operations retain their existing gates. Readers retain the existing
building/map gate and caller-specific status projection. Client visibility,
coordinates, building query parameters and feature IDs never grant access.

SQL enforces feature floor/building agreement, bounded geometry and defined
kinds. Eight-byte rowversions cover even no-op updates/deletes; successful writes
reuse transactional audit capture and commit-time cache invalidation. Labels
are rendered as text and audit-redacted. Feature removal has no operational-unit
or financial-data cascade. Normal cookie/CSRF/origin transport remains in use.
Application tests cover administrator/manager writes, unauthorized/cross-building denial, shared read geometry,
cache refresh and stale writes; they are not a hosted security acceptance.
The additive migration does not expand the previously authorized hosted batch.
The explicit Development/Local-only synthetic initializer refuses unsafe merging
and never resets existing records.

This increment affects T1/T2 (validated concurrent geometry), I1/I2
(building-scoped shared cache and safe label handling), R1 (application audit,
not new SQL trigger coverage) and E1 (explicit administrator or scoped manager authority).
Backend/frontend owners retain responsibility for these controls; operations
retains privileged SQL/key access and hosted rollout responsibility. A permitted
administrator or manager can still save an inaccurate plan. The subsequent
all-object overlap check blocks positive-area intersections at application
write boundaries, including concurrent writers, using the existing building
SQL lock before validation through commit. Touching edges are intentional.
Client-side warnings are usability feedback, not enforcement. There is no
new SQL exclusion constraint; privileged direct SQL writes and existing
saved overlaps are not automatically repaired.
No new residual-risk acceptance or engineering-scale accuracy is claimed.

### SEC-10 security logging and denial coverage (2026-12-18)

Checked Preview `3e373df3cd945a668c29893f4823f1226f2aefea` and Main
`d6d2cd42d320769a2423d2a514f62be58f082e39`. This increment reuses BE-C09,
not a second audit store, trigger implementation or claim that #105 is complete.

- **R1/R2:** previously unannotated 401/403 denials use the existing independent
  failure writer with anonymous/resolved account attribution, UTC and server
  correlation. Annotated actions keep their existing semantic record; a
  request-local marker prevents callback duplicates. Unverified building
  references never grant failure visibility. Role success diagnostics are
  emitted only after commit from existing semantic audit records.
- **I2:** reviewed application logs use fixed classifications and IDs; personal
  audit fields remain `[redacted]`. Framework HTTP/identity/EF/backchannel
  categories are excluded even under provider-specific Trace overrides.
  Logs do not copy request URLs/queries, bodies, headers, submitted identities,
  exception messages or file bytes. Failure context retains only the trusted
  route template. JSON console scopes stay disabled to exclude ambient
  request paths even when configuration enables scopes.
  See [the exact logging boundary](audit-capture.md#sec-10-security-event-coverage-2026-12-18).
- **Evidence:** `SecurityLoggingTests` covers denial capture, committed/rejected
  role logs and configuration overrides; `LocalAuthTests` and
  `MicrosoftSignInTests` exercise safe local/synthetic-provider failure logs.
  Execution results must be recorded separately; test source alone is not
  proof of passing or live Entra behavior.
- **Residual:** an audit-store outage can leave only sanitized Critical logs
  and fails the affected request. New application log sites require review;
  the category policy is not a universal message sanitizer. Operations still
  owns protected sink access/retention, and privileged SQL writers remain
  outside failure-capture guarantees. Existing backend/operations owners and
  stable threat IDs remain unchanged; no residual-risk acceptance is claimed.

### Manager repair override assessment (2026-12-15)

This uncommitted M4-02 amendment grants a specific operational privilege, not a
general authorization bypass. The server requires the exact BuildingManager
role for the work order's building before bypassing transition order or the
reporter reopen window. Administrator-only authority, other-building staff,
assigned technicians and reporters do not acquire this privilege.

- **T1/T2/E1:** required defined status/priority and eight-byte rowversions
  prevent default-valued inputs and stale overwrites. Identical status changes
  are rejected without history or notifications. Assigned still requires an
  enabled same-building technician. Status/history/audit/reporter outbox
  changes use the existing atomic save. Old auto-close deadlines cannot carry
  through reopening, and priority edits cannot restart a resolution window.
- **I1/I2:** no new read scope or private-note/attachment output is added.
  Reporter notifications retain their existing content-free payload.
- **Evidence scope:** WorkOrderActionTests adds all 56 distinct source/target
  manager status pairs, required/invalid input, stale writes and terminal
  priority authorization; workflow UI tests cover controls, conflict draft
  retention and pending-write guards. Executed results belong in the dated
  validation record; these test descriptions alone are not proof of passing.
- **Residual:** an authorized manager can intentionally make an operationally
  incorrect status choice. This requested power is visible in the UI and
  attributable through existing history/audit, not constrained by an approval
  workflow or a mandatory reason. Those are not added by this request.
  Existing threat IDs, proposed owners and acceptance boundaries remain.

### M2-02 change assessment (2026-12-15)

Source base Preview `10717ae57089e59280012ea31f0b972081685723`;
local uncommitted implementation, not a deployed or accepted review.
Existing threat IDs and residual-risk owners remain unchanged.

- **T1/T2:** availability is a constrained singleton request, not an editable
  occupancy/work-status field. Required eight-byte rowversion protects stale
  edits and unchanged replays; business write and semantic audit commit
  atomically. SQL bounds the reason and rejects space-only values; the API
  additionally rejects all-whitespace input. Unavailable does not change lease,
  financial or resident access semantics.
- **I1/I2:** staff-only reason reads require existing property-reader scope;
  writes require the exact building-manager role, not implicit administrator
  authority. Nested IDs are checked against the building. Explicit geometry
  projection and JsonIgnore keep reasons out of shared cache/map/unit lists.
  Audit text is redacted. Occupancy stays staff-only; repair severity follows
  caller work visibility; technician dashboard removes additive-role occupancy.
- **Evidence:** UnitStatusTests exercises denied roles, wrong-building IDs,
  cache isolation, stale/concurrent writes, reason bounds and redaction;
  MigrationSeedTests exercises retained-data upgrade. These are local SQL
  tests, not hosted authorization, load or retention acceptance.
- **Residual:** a legitimate manager can enter sensitive or incorrect free
  text; synthetic-only operation remains required. Backend/privacy owners
  retain responsibility for reason access, retention and any future export.
  Map status is point-in-time per read, not a transactional snapshot or live
  push/poll guarantee. No identity/provider, worker, dependency, ingress,
  delivery, secret or deployment architecture is added; ADR 006 is unchanged.

STRIDE means **S**poofing, **T**ampering, **R**epudiation,
**I**nformation disclosure, **D**enial of service, and
**E**levation of privilege. The register below identifies plausible abuse,
existing mitigations, evidence, remaining work and proposed accountable roles.
It is a design/source review, not an exploit finding, penetration test, ASVS
certification, or blanket completion of the other SEC issues.

Priority is qualitative, not a measured likelihood or accepted risk:

- **High:** a boundary failure could expose another household/building,
  change money/access/history, disclose credentials, or compromise delivery.
- **Medium:** bounded availability, operational or defense-in-depth risk whose
  deployment impact still needs evaluation. This does not mean safe to ignore.

An implemented control is not necessarily exhaustively tested or deployed.
The [evidence ledger](#6-validation-evidence-and-its-limits) distinguishes source
review, executed tests, and checks still required. Named owner roles are
**proposed responsibilities**, not new assignments or human approval.

### Operating assumptions

1. Use synthetic data only. Residents, managers, technicians and administrators
   are authenticated but not mutually trusted. An administrator is not
   automatically a manager for manager-only writes.
2. The browser, request fields, resource IDs, filenames, forwarded headers and
   uploaded bytes are untrusted. UI visibility, a valid GUID, CORS and an FK
   are not authorization.
3. Compose is a single-workstation development/demo profile, not a hardened
   internet service. Host administrators and Docker access control the
   containers, secrets and volumes; application RBAC cannot constrain them.
4. Entra configuration, edge TLS, cloud grants, secret stores, backups and log
   retention must be verified by their operators for each hosted environment.
   Configuration examples and passing local tests do not establish that.
5. External payment processing, email/SMS, a distributed cache and external
   PDF processing/delivery are not modeled as existing services. Payments are
   simulated, notifications are in-app, and lease PDFs are private SQL
   attachments. Adding external services changes this model.

Sources: [README production status](../../README.md#production-status),
[hosting ADR 002](../adr/002-database-engine-and-hosting.md),
[frontend ADR 006](../adr/006-nextjs-frontend.md),
[M1](../specs/m1-identity-and-sessions.md),
[M4](../specs/m4-maintenance-lifecycle.md),
[M5](../specs/m5-utilities-and-billing.md) and
[M6](../specs/m6-announcements-and-notifications.md).
Existing Proposed ADRs remain Proposed.

## 2. Assets and security objectives

The [data model](data-model.md) and [dictionary](data-dictionary.md) remain the
authoritative schema; this is a security grouping, not a new data store/model.

| Asset | Contents / objective |
| --- | --- |
| A1 Identity and session material | Entra server credential, authorization codes/provider tokens while processing sign-in, local password hashes, protected cookie tickets, SQL Sessions, and Data Protection keys. Prevent impersonation, replay and unintended persistence/disclosure. Provider tokens are not stored in the browser or session ticket. |
| A2 Role and relationship data | Enabled accounts, building-scoped grants, people, household membership, effective ownership, leases and occupancy. Preserve server-side role **and** object/time scope. |
| A3 Operational/personal content | Building addresses/contact, unit geometry, resident associations, repair descriptions/comments/photos, private staff notes, announcements and personal inbox. Prevent cross-user disclosure and unauthorized writes; collect only permitted synthetic data. |
| A4 Financial/history integrity | Readings/corrections, tariffs, issued statements/lines, simulated payments and workflow history. Preserve correct allocation, concurrency, immutable issued content and retry safety. |
| A5 Audit and diagnostics | Semantic and database-trigger audit, actor/outcome/correlation and operational logs/exports. Preserve trustworthy, scoped evidence without copying secrets/free text. SQL audit immutability is not protection against the host/SQL administrator. |
| A6 Runtime and delivery authority | SQL runtime/initializer credentials, mounted secrets, persistent SQL/key volumes, source/lockfiles, CI tokens, Azure publication identity and image digests. Prevent privilege escalation or substitution of the code that enforces A1-A5. |

## 3. Data-flow diagram and trust boundaries

This logical diagram describes the current code paths. Process separation
does not imply separate hosts, firewalls or deployment verification.
P1 contains the public Node front door and loopback-only internal Next.js
listener. P3 runs **inside the API process**, not in a separate worker service.

```mermaid
flowchart LR
    U["E1: user browser / untrusted requests"]
    IDP["E2: Microsoft Entra ID"]
    OP["E3: authorized workstation / deployment operator"]
    subgraph APP["Application runtime (local Compose or operator-configured hosting)"]
        P1["P1: Node front door + Next.js / same-origin proxy"]
        P2["P2: ASP.NET Core API / auth / resource policies"]
        P3["P3: scheduled operations (same API process)"]
        M["P4: one-shot schema / login initializer"]
        K[("D2: Data Protection key files")]
        S[("D3: runtime secret inputs")]
        L["D4: stdout diagnostics / operator-managed collection"]
    end
    subgraph DATA["SQL service boundary"]
        DB[("D1: SQL business, session, attachment, outbox and audit tables")]
    end
    U -->|"F1: pages, API requests, cookie + CSRF; replies / downloads"| P1
    P1 -->|"F2: proxied HTTP(S) requests / upstream responses"| P2
    U <-->|"F3: provider sign-in; code returns through F1/F2"| IDP
    P2 <-->|"F4: HTTPS metadata / code exchange / token validation"| IDP
    P2 <-->|"F5: parameterized reads, transactional writes and audit"| DB
    P3 <-->|"F6: locked jobs / outbox to recipient inbox"| DB
    M -->|"F7: migrations and runtime-login provisioning"| DB
    OP -->|"F8: approved secret provision / bootstrap / restore"| S
    S --> P2
    S --> M
    P2 <--> K
    P2 -->|"F9: sanitized request / failure diagnostics"| L
    P1 -->|"F9: sanitized proxy diagnostics"| L
    OP -->|"F8: controlled volume / recovery access"| DB
    GH["E4: GitHub source / Actions"]
    REG[("E5: Azure Container Registry")]
    GH -->|"F10: build / scan; OIDC-authorized image push"| REG
    REG -->|"F11: operator-selected image pair / digest pull"| APP
```

| Boundary | What crosses it; required trust decision |
| --- | --- |
| B1 Browser to public origin (F1) | All roles share the API surface. The session cookie authenticates the user; antiforgery validates mutation requests against CSRF, not user identity. SQL grants and relationships authorize data. Local Compose publishes frontend `127.0.0.1:8090` and API `127.0.0.1:8080` over HTTP. Hosted public TLS and HSTS are an operator responsibility, not provided by those loopback bindings. |
| B2 Frontend to API (F2) | The frontend is not a trusted role assertion or direct SQL client. Compose uses `http://backend:8080`; hosted installations must configure the backend origin and edge protection. The internal Next.js listener is loopback-only. A caller can reach the API directly where exposed, so it must independently enforce controls. |
| B3 Identity provider (F3/F4) | Entra identity is mapped to an enabled application account. Code/PKCE, issuer/audience/signature/lifetime/tenant checks, nonce/correlation cookies and fixed workspace return destinations constrain sign-in. Identity validation alone grants no role. |
| B4 API / worker to SQL (F5/F6) | One runtime identity can CRUD application tables across buildings. Application resource checks remain essential; no database row-level tenant isolation is claimed. Worker authority is system-level and must derive recipients/scope from stored relationships. |
| B5 Privileged setup, keys and persistent storage (F7/F8) | The one-shot initializer uses elevated SQL credentials, unlike the API. Local DPAPI protects credential files at rest for the current Windows user, not against that user/administrator. Key or SQL-volume access can defeat higher-level guarantees. |
| B6 Application to diagnostics / exported files (F1/F9) | Responses, downloads, audit views and logs can leave the application's permission context. Only authorized output and redacted diagnostics should cross; sink access/retention are separate controls. |
| B7 Source / CI / Azure / image consumer (F10/F11) | Reviewed source and locked dependencies become executable images. GitHub-to-Azure OIDC and registry permissions authorize publication, not application users. Pulling verified images into disposable Compose is not proof of a hardened cloud deployment. |

Implementation anchors: [Compose](../../docker-compose.yaml),
[front door](../../frontend/server.cjs), [active API proxy](../../frontend/src/app/[surface]/[...path]/route.ts),
[startup pipeline](../../backend/Program.cs),
[Microsoft sign-in](../../backend/Shared/MicrosoftAuthentication.cs),
[sessions](../../backend/Shared/SessionAuthentication.cs),
[scheduler](../../backend/Shared/ScheduledOperations.cs),
[initializer](../../backend/Shared/DatabaseInitialization.cs) and
[publication workflow](../../.github/workflows/publish-images.yml).

### Representative end-to-end flows

- **Sign-in/session:** Entra returns a code through the public origin; the API
  exchanges/validates it server-side, resolves an enabled account and creates a
  SQL-backed session/protected cookie. The browser sends the cookie for later
  requests and obtains an antiforgery token for mutations. Local Development
  instead verifies a framework password hash; logout revokes the SQL session.
- **Read/write/download:** the API resolves stored grants and the target's
  actual building/ownership/assignment before querying or mutating. Successful
  domain writes and their semantic audit/outbox records share a transaction.
  Authorized attachment reads return SQL-stored bytes with an ID-based name;
  they do not expose a static upload directory.
- **Scheduled delivery:** a timer uses a SQL transaction-owned application lock
  for lifecycle/announcement/outbox work. The outbox becomes recipient-specific
  in-app notifications. It is not an external broker or email sender.
- **Delivery/recovery:** CI builds and scans images; the OIDC-enabled publish job
  pushes a matching image pair and verifies pulled digests/smoke behavior.
  Operators separately own runtime secrets, migrations, persistent-volume
  protection and restores.

## 4. STRIDE threat and mitigation register

Evidence IDs refer to section 6. A mitigation listed here is source-reviewed,
not risk acceptance. Each residual needs the relevant owner to verify or
remediate it; linking an existing task does not complete or reassign that task.

### Spoofing

| ID / priority / target | Abuse and current controls | Residual risk / disposition and proposed owner |
| --- | --- | --- |
| S1 / High / A1, B1/B3 | Forged provider identity or replayed/stolen session impersonates a user. [Entra configuration](../../backend/Shared/MicrosoftAuthentication.cs) enables code/PKCE and token/tenant checks, saves no tokens, and checks enabled-account mapping. [Session validation](../../backend/Shared/SessionAuthentication.cs) checks SQL revocation, enabled account and idle/absolute expiry on requests; cookies are Secure/HttpOnly/SameSite Strict. E1/E2. | Cookie theft remains useful until expiry/revocation; host/key compromise defeats ticket protection. Real-tenant browser behavior, Entra tenant policies and deployed key management need environment evidence. Backend + identity/deployment owners; [SEC-02 #131](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/131), [SEC-08 #212](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/212). |
| S2 / High / A1/A6, B1/B2/B5 | Spoofed forwarded scheme or an unintended local-auth deployment weakens transport/identity assumptions. The backend ignores client forwarding headers, and [startup](../../backend/Program.cs) rejects both the broad forwarded-headers switch and the retired proxy IP configuration. An explicit [App Service opt-in](../../frontend/README.md#frontend-https-and-cookie-sessions) relies on HTTPS Only ingress and requires an App Service instance and Entra mode. The local HTTP-CSRF exception still requires Development, Local mode and a localhost public origin. E3. | The backend cannot attest the slot's HTTPS Only setting or that clients cannot reach the container directly. The deployment owner must verify both before enabling this profile, then verify HSTS, the Secure CSRF cookie and hosted writes before routing traffic. Local Compose SQL trusts its server certificate; verify hosted SQL certificate validation separately. [SEC-05 #136](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/136), [SEC-06 #211](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/211). |

**S2 transport follow-up (SEC-06):** Frontend HSTS is scoped to the public
frontend origin and requires an explicit App Service HTTPS Only opt-in; its
value cannot be supplied by an upstream response or a forwarded request
header. The API adds HSTS after resolving the trusted HTTPS scheme. These
are source and local-test controls, not Azure configuration evidence.
Deployment owners must verify both HTTPS Only settings, absence of direct
container exposure, headers on the serving image pair and the hosted CSRF
and Entra write flow using the [SEC-06 checklist](../operations/app-service-delivery.md#sec-06-transport-and-header-checks).

### Tampering

Lease drafts are building-scoped and separate from effective leases. For T2,
draft creation, activation, and unit reclassification share a unit lock.
The [lease integrity tests](../../backend.Tests/LeaseIntegrityTests.cs)
check both classification interleavings on SQL Server and verify that the
rent shown to the manager matches the persisted and audited terms. The
backend/domain owner maintains this invariant; direct SQL writers outside
the application transaction are not covered.

M3-05 (I1): the as-of-date property roster rechecks building-staff scope
on each read, including archived units. Resident or technician access to
the unit page does not grant roster access. The lookup only projects a stable
row identifier, display name, and independent ownership/occupant flags;
logical deletion masks the display name. Responses are `no-store` and
bypass the workspace cache. Authorized staff can still see current names
in their unit's history; the backend owner maintains this access boundary
and the privacy owner maintains retention policy. No erasure is implied.

Lease notes are bounded plain text for manager handoffs. Only a scoped
manager can read them; the resident/unit history and lease mutation responses
do not include them, and audit redacts the value. The backend owner maintains
the projection and redaction boundary; building managers must avoid entering
sensitive personal information. Notes follow lease retention; automated
erasure or separate note retention is not part of this slice (SEC-13).

For T2, cancellation, renewal, and activation recheck the draft or predecessor
under the shared unit lock. Termination also takes the billing-building lock
and checks the lease version and issued boundary. Its free-text reason has the
same manager-only and redaction boundary as notes. The backend/domain owner
maintains these guards; privileged SQL writers are outside this evidence.

Renewal membership continuation requires explicit manager opt-in. Only
members of the predecessor household ending at its boundary can receive new
dated periods; deleted contacts and people with overlapping planned periods
are excluded. No account or role is granted, and resident access continues
to require the existing building role and membership checks. The domain
owner maintains the approval and scoping rules.

For T2, natural ending uses the worker jobs lock and the unit lock, rechecks
state under that lock, and persists the marker with one scoped System audit
record. The existing worker owns this transition and cannot reopen or
terminate a lease. The backend/domain owner maintains the guard and
the UTC boundary.

**M3-06 recipient extension (2026-12-17, T2/I1, F6):** expiry notices also
target enabled accounts for non-deleted people with the lease building's
Resident role and household membership overlapping the remaining lease
interval. Current and upcoming tenants qualify; former members, owners
without tenant membership, unrelated technicians and other-building grants
do not. The manager/admin audience is unchanged. The union and existing
per-lease/account outbox key prevent dual-role or repeat-run duplicates;
outbox/inbox writes and natural ending still commit or roll back together.
The focused `LeaseExpiry` SQL/API cases in
[ApiTests](../../backend.Tests/ApiTests.cs) exercise audience exclusions,
private inbox/read actions, concurrent retries and notification failure.
Payloads remain content-free metadata; no contacts, notes or termination
reasons are copied. The backend/domain owner maintains recipient scope.
The worker holds the building and unit guards in that order and rechecks the
date window before selecting recipients. This prevents a concurrent
amendment from consuming a future reminder's key against an obsolete end date.
Eligibility is checked at enqueue time, not retroactively on retained inbox
history. The ID in the inbox is not an access grant: the lease detail endpoint
rechecks the unit lease-history policy and does not distinguish inaccessible
lease IDs from unknown IDs. The UI derives building scope from that authorized
response, not the current selection or a return URL. Accountless
tenants have no inbox, and external transport/provisioning remains out of
scope. This is local implementation/test coverage, not hosted verification
or completion of all BE-C08 job-health criteria.

| ID / priority / target | Abuse and current controls | Residual risk / disposition and proposed owner |
| --- | --- | --- |
| T1 / High / A2-A4, F1/F5 | Malformed/injected fields alter queries, execute markup or change unintended fields. MVC annotations and constrained request models validate input; EF LINQ and parameterized SQL handle stored/query values. Repair/announcement text is rendered as React text, not rich HTML. Enforced nonce CSP and output headers provide defense in depth. E1/E9; [input/output sources](#5-cross-cutting-controls-and-known-limits). | Plain-text rendering does not sanitize HTML or justify adding a markup renderer. New raw SQL, rich text, document routes or export columns require explicit review/tests. Local checks do not certify hosted ingress or every spreadsheet client. Backend + frontend owners; [SEC-04 #135](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/135). |
| T2 / High / A4/A5, F5/F6 | Concurrent/replayed business writes duplicate payments, change issued bills, overlap leases or leave success audit for rolled-back operations. Domain validation, rowversions, operation-specific SQL locks/transactions, unique keys, immutable-history triggers and scoped payment replay keys protect these invariants. [Audit capture](audit-capture.md) distinguishes committed/rejected operations. E4. | These are operation-specific, not universal idempotency/ETag guarantees. A permitted manager can still submit incorrect source readings; immutable history does not prove the real-world input. Backend/domain owner; preserve [API conventions](api-conventions.md) and [integrity rules](data-integrity.md). |
| T3 / High / A3/A6, F1/F5 | A misleading or resource-heavy upload carries active content or sensitive metadata. [Repair](../../backend/Modules/Maintenance/WorkOrdersController.cs) and [lease PDF](../../backend/Modules/Occupancy/LeaseDocumentsController.cs) uploads enforce resource scope, content checks, a 2 MiB file cap and a 2,200,000-byte request cap. Private SQL stores bytes and the server derives attachment names and media types. E5 and the M3-08 tests. | Content checks are not full parsing, malware scanning or metadata scrubbing. No per-order photo-count cap is enforced. Full shared SEC-07 acceptance and real-data rollout remain separate. Backend owner; [SEC-07 #137](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/137). |
| T4 / High / A2-A4, B1/B2 | An attacker induces a signed-in browser to mutate records from another site. [Antiforgery/cookie setup](../../backend/Shared/SessionAuthentication.cs) and [request middleware](../../backend/Program.cs) validate mutation tokens outside the nonlocal Testing shortcut; application cookies use SameSite Strict. **SEC-05 update (2026-12-15):** if an unsafe request supplies `Origin`, the backend requires an exact match to configured `Cors:Origins` before antiforgery validation. CORS preflight and mutation tests cover allowed and untrusted origins in [LocalAuthTests](../../backend.Tests/LocalAuthTests.cs). OIDC has separate nonce/state protections. E2/E3. | CORS is not authorization or a substitute for CSRF. Requests without Origin still rely on antiforgery and SameSite controls. Direct integration tests do not establish all browser/origin combinations or hosted SameSite behavior; verify the actual proxy and public HTTPS origin before hosted acceptance. Backend + frontend/deployment owners; [SEC-05 #136](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/136). |

### Repudiation

**BE-C08 T2/R2/I1/D2 amendment (2026-12-22, F6):** overdue marking rechecks
the unpaid balance under the payment API's statement guard, preventing a
payment committed before that guard from producing a stale overdue notice.
Auto-close keys include the resolution timestamp, preserving duplicate
suppression without suppressing a later manager reopen/resolve event.
Reminder discovery materializes at most 100 distinct pending leases in
stable ID order and retains the building-before-unit guards and recipient
recheck. Recipient fan-out and total SQL work are not thereby bounded at
100; no rate-budget, throughput or distributed-capacity guarantee is added.

The existing worker emits five named per-job Success records and a batch
summary with shared run ID/batch UTC times and committed counts at Information
level, without titles, notice bodies or recipient/resource IDs. Failed attempts
produce per-job `BatchFailed` records with unconfirmed commit and unknown
counts, not false successes for earlier stages. Cancellation records Cancelled,
not Success or a processing failure. A failed acknowledgment alone cannot prove
database rollback. The separate failure audit and redacted worker Error log
remain; the worker's failure correlation matches the run ID.
During shutdown, SqlClient errors are normalized to cancellation only when
every error is 0/class 11/state 0 and the operation token is cancelled,
including duplicate cancellation signals; other SQL errors still follow
failure auditing and logging. The regression waits for a verified SQL lock
wait before cancellation, covering the driver-error path rather than only
cancellation before command execution.
Health is instance-local and resets on restart; protected log collection
and retention remain the operations/audit owner's R2 responsibility.
The backend/domain owner maintains T2/idempotency and recipient scoping;
operations/backend owners retain D2 capacity/backpressure ownership.
[ScheduledOperationsTests](../../backend.Tests/ScheduledOperationsTests.cs)
exercise actual worker failure/recovery and private-payload exclusion,
payment contention, concurrent reruns, UTC boundaries and backlog progress.
This is local SQL evidence, not hosted risk acceptance; see
[BE-C08 evidence and limits](../specs/be-c08-scheduled-jobs.md).

| ID / priority / target | Abuse and current controls | Residual risk / disposition and proposed owner |
| --- | --- | --- |
| R1 / High / A4/A5, B4/B6 | An actor denies a role change, failed write or financial correction. Semantic events, failure hooks and complementary SQL triggers record actor/outcome/safe changes/correlation; SQL guards protect append-only records. Failed audit writes surface sanitized Critical diagnostics rather than pretending durability. E4; [hybrid audit](audit-capture.md#complementary-database-capture-extension-2026-12-13). | Trigger coverage is the documented eleven tables, not all SQL. Rejected external SQL cannot create durable trigger audit; a SQL outage can leave only logs. A privileged DBA can bypass application protections. Backend + operations owners; [SEC-10 #214](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/214). |
| R2 / Medium / A5, F5/F9 | A direct SQL writer forges attribution or an untrusted request reference is mistaken for identity. Database context cleanup is cancellation-independent; malformed metadata is rejected. HTTP-generated error IDs correlate responses/logs; database `SESSION_CONTEXT` does not authorize requests. E1/E4. | Correlation and claimed SQL actor metadata are not cryptographic proof. Generic logs have no defined durable central sink, retention or tamper-evidence in Compose. Operations/audit owners must define protected collection and distinguish Unknown/System/application actors. [SEC-10 #214](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/214). |

### Information disclosure

| ID / priority / target | Abuse and current controls | Residual risk / disposition and proposed owner |
| --- | --- | --- |
| I1 / High / A2-A4, B1/B4 | A user guesses another building, repair, statement, ownership, attachment, audit or inbox ID, or learns data through lists/totals/cache. Fallback authentication, stored-grant building policies and relationship-filtered queries gate access; private notes have a separate staff endpoint. Cache authorization precedes lookup; caller/building keys constrain reuse. E3/E6. | Representative permission tests are not proof for every operation. Changes to time-based ownership/membership and new projections must be checked against the route/permissions inventory, including totals and denied-write side effects. Backend owner; [SEC-03 #210](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/210), [M1-05 #6](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/6). |
| I2 / High / A1/A3/A5, B6 | Exceptions, logs or audit serialize credentials, personal/free text or file bytes. SEC-11 uses safe correlated ProblemDetails; SQL diagnostics omit raw exception messages/submitted values; frontend diagnostics use fixed classifications/allow-listed network codes. Audit uses field allowlists and redacted text. E1/E4. | Tested event families do not prove every framework/identity log category is redacted. Keep token/PII debugging off; audit all important security event families and sink access. Backend + frontend/operations owners; [SEC-10 #214](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/214) remains separate from closed SEC-11. |
| I3 / High / A1-A6, B5/B6 | SQL backups, key/secret files, downloads or snapshots expose data outside API checks. Compose does not publish SQL; separate runtime/initializer secrets limit routine exposure. DPAPI/ACL helpers protect the local credential file, not live processes. Authorized CSV/download endpoints restrict application access. E5/E7. | No production at-rest encryption, backup custody/retention, erasure or key-recovery process was verified. Synthetic-only data is required; immutable financial/audit history constrains deletion design. Deployment + privacy owners; [SEC-08 #212](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/212), [SEC-13 #139](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/139). |

**SEC-13 (I1-I3):** The authenticated self-profile read derives its person
from the enabled session account, projects only name, email and phone, and
disables response and workspace caching. The API rejects a mismatched expected
account even if the cookie changes and changes back between identity checks.
The dashboard clears the contact view on session changes, or on blur when
cross-tab messaging is unavailable. It renders values as text and does not
persist them in browser storage.
The [privacy design](../operations/privacy-and-retention.md) inventories
identifying fields and secondary copies, defines synthetic-data retention
and separates logical deletion from future anonymization. Tests cover caller
isolation and view-state changes. Operators still own cleanup, retention
configuration and copy custody; no real-data approval, live erasure, or
automated retention is claimed.

### Denial of service

**DB-C05 I1/D2 storage/worker assessment (2026-12-22):** two covering physical
index replacements reduce the measured inbox/queue read work without changing
recipient authorization, page/batch limits, delivery authority, SQL grants,
deduplication, transaction/app-lock ownership or retained rows. No client,
export, cache or external communication path is added. The
[indexing evidence](index-tuning.md) uses only uniquely isolated synthetic SQL
databases and sanitized-by-construction plan parameters, not a retained app
database or real resident data. No credentials/connection strings are exported.
Real-SQL tests cover recipient predicates, read-state and pending-state changes,
unique-key/FK rejection, exact index metadata and full-row rollback preservation.
This supplements, not replaces, existing API authorization/worker tests.
INCLUDE values increase inbox storage and read-state write maintenance; index
DDL can block and consume log/space. No production capacity, online migration,
retention or multi-instance improvement is claimed. Existing backend/operations
owners retain I1/D2 and rollout-capacity residual-risk responsibility; hosted
approved-batch scope is not expanded.

**M2-07 I1/I2/D2 amendment (2026-12-21):** the new unit-detail projections check
the readable building and exact building/unit pair before returning attributes,
then independently recheck each requested domain. Lease scope is shared with the
existing reader; statement scope retains billed-period membership; technicians
receive assigned repairs, not tenancy or finance. Actual occupancy is limited to
staff/current own-unit residents. Private section flags grant no authority.
No person/household names, contact details, private notes/reasons or raw audit
JSON enter the new summary/history DTOs. Counts and SQL pagination follow the
authorized predicates; page size is bounded to 100 and each meter embeds at most
five effective readings. Scope changes clear frontend data and ignore late
settlements; server projections are not added to shared geometry caching.
Evidence: `backend.Tests/UnitDetailsTests.cs` (real SQL) and
`frontend/src/unit-detail.test.tsx`, with browser evidence recorded in the M2 spec.
These checks do not establish production scale or concurrent role-revocation
consistency beyond the existing per-request checks/cache lifetime. Backend and
frontend owners retain the I1/I2/D2 residual-risk ownership above.

| ID / priority / target | Abuse and current controls | Residual risk / disposition and proposed owner |
| --- | --- | --- |
| D1 / High / A1, B1/B3/B4 | Password guessing or repeated sign-in exhausts password hashing, SQL sessions or provider work. Local login has a named fixed-window limiter (10 requests per minute), generic failures/dummy hashing and five-failure/five-minute account lockout; a global per-principal/IP limiter also exists. E3; [login](../../backend/Modules/Identity/LocalAuthController.cs); [throttle test](../../backend.Tests/LocalAuthTests.cs). | The named limiter is attached to local login, not proof of dedicated Microsoft challenge throttling. Process-local budgets do not coordinate across instances and peer IPs may identify a proxy. Account lockout can itself deny a user. Identity/backend + deployment owners; [SEC-12 #138](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/138). |
| D2 / Medium / A3-A6, F1/F5/F6 | Large/repeated uploads, exports or job backlogs exhaust memory, SQL locks/storage or connections. File limits, page size 1-100, the 10,000-row export cap, finite proxy timeout, bounded worker batches on several scans and a transaction-owned job lock reduce load. E5/E6; [scheduler](../../backend/Shared/ScheduledOperations.cs). | Not all worker queries are bounded; rate budgets, storage quotas, cleanup/backpressure and multi-instance capacity have not been established. Local SQL/key volumes and the shared workstation remain single failure domains. Operations/backend owners; [SEC-07 #137](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/137); broader endpoint-abuse limits are outside Core sign-in throttling. |

### Elevation of privilege

| ID / priority / target | Abuse and current controls | Residual risk / disposition and proposed owner |
| --- | --- | --- |
| E1 / High / A2/A6, B1/B4/B5 | A manager grants admin/other-building access, or a runtime identity acquires schema authority. Account/role administration and scoped invitations check stored roles/targets; enabled status and stale versions are enforced. The initializer grants application CRUD but denies migration-history writes and verifies absence of admin/schema permissions. E3/E7. | Runtime CRUD spans all application data, including authorization tables: application compromise remains powerful. No SQL row-level isolation or hostile-DBA containment is claimed. Opt-in Azure SQL managed identity does not prove a deployed least-privilege grant. Backend + database/deployment owners; [SEC-14 #216](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/216). |
| E2 / High / A6, B7 | Malicious dependencies/actions/source or an overprivileged delivery identity substitutes trusted images or changes SQL firewall access. CI uses locked installs, pinned action commits, scanning gates and read-only default token permissions. The publish job verifies pulled images match the scanned pair. The opt-in hosted SQL probe requests OIDC only after successful publishing and uses a separate identity per target. E8. | Workflow code cannot prove live environment reviewers, federated subject restrictions, registry roles or artifact provenance/signatures. The probe's firewall role can change any rule on its assigned server, and any authorized workflow in the same GitHub environment can request that identity. Release/deployment owners must verify live grants, reviewer restrictions and firewall cleanup before enabling a probe. [SEC-08 #212](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/212), [SEC-09 #213](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/213), [SEC-14 #216](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/216). |

## 5. Cross-cutting controls and known limits

- **PX-03 scanner maintenance (2027-01-01, I3/E2):** the
  [Git-history configuration](../../.gitleaks.toml) retains Gitleaks defaults
  and permits only the exact noncredential `px03-synthetic-csrf` response
  marker in the intercepted `frontend/e2e/data-view-states.spec.ts` fixture,
  with both selectors required. Ryan explicitly approved that scope; the
  [scan policy](../operations/security-scanning.md#px-03-git-history-false-positive-scope-2027-01-01)
  records approval and maintenance requirements. Pinned-scanner controls
  detect a different marker in that file and the same marker in another
  file; the local full-history scan on source `9e457ad` reports zero findings
  with this configuration. Published-head CI remains separate verification.
  This is not risk acceptance for a real credential or permission to inspect
  unredacted logs. Default rules, image-secret gates, history scanning,
  runtime CSRF/session controls and stable threat IDs remain unchanged.
  Maintainers retain responsibility for reviewing the exact scope on scanner,
  fixture and release changes; pattern-based detection still cannot prove
  absence of all credentials. The separately authorized `ws@8.23.4` and
  `js-yaml@4.3.3` patches passed the hosted frontend audit; remaining Moderate
  findings are not declared resolved or accepted.
- **Frontend runtime amendment (2026-12-22, E2/I3):** the approved pinned
  Alpine/musl base removes the frontend's vulnerable Debian glibc dependency.
  The final image copies a cleaned filesystem into `scratch`, so SDK layers
  containing removed npm/Yarn/Corepack, APK and shells are not delivered.
  Installed-package metadata and retained notices remain available; scans
  are not defeated by deleting vulnerability records. The existing CA bundle,
  numeric non-root identity, health entrypoint and writable Next cache are
  preserved. [Image-contract checks](../../scripts/Test-FrontendImage.ps1)
  cover these properties and execute native Sharp processing in PR and
  publication workflows. The production build and existing HTTP/browser,
  all-severity secret and unfixed High/Critical gates remain required.
  This is incremental dependency maintenance, not a penetration test or
  acceptance of other risks. Release/deployment owners retain responsibility
  for base refreshes, the custom runtime assembly, native-module compatibility,
  final component/license inventory and live hosting controls. No identity,
  ingress, secret input, SQL authority or stable threat ID changes.
- **Input/output:** [MVC setup](../../backend/Program.cs) suppresses rejected
  values/parser internals in errors. Representative
  [repair](../../frontend/src/maintenance.tsx) and
  [announcement](../../frontend/src/pages.tsx) bodies render as React text,
  with no rich-text parser. [Nonce CSP](../../frontend/src/proxy.ts) is
  applied to the listed document routes; [Next headers](../../frontend/next.config.ts)
  include nosniff, no-referrer and frame denial. See the [rendering contract](frontend-rendering-strategy.md#sec-04-plain-text-output-and-content-security-policy)
  for its scope and limits.
- **Queries and export:** Active application SQL uses EF LINQ, interpolated
  EF methods that bind values, or fixed SQL with explicit parameters where
  needed (e.g. [audit context](../../backend/Shared/DatabaseAuditContext.cs)).
  The [initializer](../../backend/Shared/DatabaseInitialization.cs) binds a
  length-limited password and quotes it inside the separate `CREATE LOGIN`
  DDL, not via a request-supplied SQL identifier. The
  [CSV export](../../backend/Modules/Communications/CommunicationsController.cs)
  requires building read scope, bounds rows, emits a quoted title field with
  doubled quotes and prefixes spreadsheet formula starters with an apostrophe.
  This verifies the emitted format, not behavior in every spreadsheet/import mode.
- **Proxy destination:** the active Next.js API proxy uses the configured backend
  origin and copies the request path/query, not a caller-selected target origin.
  Its origin validation rejects credentials and non-HTTP(S) URLs. Configuration
  remains operator-trusted; this is not an egress firewall or protection against
  compromise of the frontend process.
- **Transport:** use the latest dated
  [deployment spec](../specs/ops-c04-deployment-and-bootstrap.md#certificate-free-local-login-2026-12-11),
  not superseded HTTPS examples. Current Compose is HTTP on loopback/private
  service networking, with `Encrypt=true;TrustServerCertificate=true` for local
  SQL. The [opt-in Azure SQL profile](../../backend/Shared/SqlConnectionSettings.cs)
  requires encrypted, certificate-validated managed-identity connections; its
  existence is not deployed configuration evidence.
- **Cache:** [ADR 005](../adr/005-local-read-cache.md) documents authorization
  before lookup, scoped keys, post-commit invalidation and a 30-second per-process
  expiry. There is no distributed invalidation. The
  [frontend cache](../../frontend/src/workspace-cache.ts) is in-memory and
  account/scope-bound; it is not an authorization layer or credential store.
- **Secrets/delivery:** follow the
  [secrets guide](../operations/secrets-and-identity.md) and
  [scan/exception policy](../operations/security-scanning.md).
  This review inspected empty vulnerability-exception lists in the three
  repository Trivy YAML files at the pinned baseline, not a fresh scan.
  Live rotation or grant changes require separate authorization.
- **SEC-08 control update (I3/E2):** common credential-file shapes are excluded
  from Git and both app Docker contexts, including nested files before `COPY`.
  [Scratch-context regression](../../scripts/Test-SecretBuildContexts.ps1)
  checks the policy without putting fixtures in real app contexts.
  [Image-secret gating](../../scripts/Test-ImageSecrets.ps1) uses the declared
  Trivy release via the same commit-pinned installer as the vulnerability
  gates. It scans immutable local target IDs, blocks filesystem/configuration
  findings at every severity and prints counts rather than matches. Both PR
  and publication workflows run these gates; the vulnerability gates remain.
  The gate isolates caller `TRIVY_*` settings and cached analysis and applies
  a [repository secret policy](../../.github/trivy-image-secrets.yaml) that
  scans delivered Markdown, test, example, vendor, locale and system library
  paths. A private scan-only
  archive retains the inspected image's ordered layers without the history
  hints Trivy uses to skip base layers. Both the original and supplemental
  scans must pass. The archive adds regular `node_modules` file copies at
  synthetic paths so the pinned analyzer's hard-coded directory skip does
  not hide runtime dependency findings. Archive binding and all newly
  included paths have regression tests. Pattern and other built-in rule
  limitations remain.
  The [rotation runbook](../operations/secret-rotation.md) documents issuer
  revocation, source/consumer cutover, verification and recovery without
  misrepresenting initialization as rotation.
  Rotation preparation retains the confirmed Compose project and other
  DPAPI inputs, and checks that SQL recreation will use the running image
  rather than an unexpectedly updated local tag. Scanning is pattern-based;
  arbitrary filenames, builder-cache exposure and live issuer/session recovery
  still require operator review. No live rotation or cloud grant change is
  claimed, and no existing High residual is automatically accepted.

## 6. Validation evidence and its limits

**Source review performed for this model:** the linked baseline code/specs,
control configuration and representative test bodies were inspected on
2026-12-15. Tests named below establish the intent/coverage of an existing
check; only the explicitly executed entries claim a passing run.
This documentation-only change does not add or rerun unrelated test suites.

| ID | Inspectable source / regression evidence | Execution / limit |
| --- | --- | --- |
| E1 Safe errors and correlation | [API tests](../../backend.Tests/ApiTests.cs): `InvalidInputReturnsProblemDetailsAndTraceId`, malformed input and safe database failures; [Microsoft tests](../../backend.Tests/MicrosoftSignInTests.cs): invalid identities and incompatible Accept; [proxy tests](../../frontend/src/app/[surface]/[...path]/route.test.ts), [configuration tests](../../frontend/src/app/config.json/route.test.ts), [HTTP server tests](../../frontend/server.test.cjs). | Fresh integrated Preview `1598640` SEC-11 run: **40/40** focused SQL/contract tests, **17/17** frontend transport/config/client tests, **8/8** HTTP server tests. [Recorded results/limits](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/215#issuecomment-7738768345). No universal redaction or deployed Entra claim. |
| E2 Provider/session authenticity | [MicrosoftSignInTests](../../backend.Tests/MicrosoftSignInTests.cs): wrong issuer/tenant/audience/signature/nonce, expiry, disabled/unknown account, token-free cookie and logout replay. | The complete Microsoft test class is included in E1's fresh SQL filter. It uses a synthetic provider, not an actual tenant/browser policy. |
| E3 Auth, authorization and CSRF | [LocalAuthTests](../../backend.Tests/LocalAuthTests.cs), including `LocalLoginAllowsSignInAndThrottlesTheEleventhRequest`: password/CSRF/logout, expiry, disabled account, App Service HTTPS opt-in, forwarded-header and obsolete proxy configuration rejection, trusted immediate proxy, SEC-05 CORS preflight and unsafe-origin cases; [MicrosoftSignInTests](../../backend.Tests/MicrosoftSignInTests.cs): `AppServiceEntraWriteRequiresCsrfTokenAndAllowedOriginOverContainerHttp` verifies an authenticated write with synthetic Entra sign-in and HTTP to the test server, and rejects writes with a missing CSRF token or untrusted origin; [PermissionTests](../../backend.Tests/PermissionTests.cs): stored roles, building denial, resident/technician/admin boundaries and invitation scope; [OwnershipTests](../../backend.Tests/OwnershipTests.cs): effective ownership still requires role/scope. | The 2026-12-16 SEC-05 baseline passed **31/31** isolated-SQL `LocalAuthTests` before the App Service profile replaced the proxy allowlist. The [App Service follow-up](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/350) passed **51/51** isolated-SQL tests across `LocalAuthTests` and `MicrosoftSignInTests`, including both obsolete configuration cases. After adding SEC-12 coverage, the focused SQL run passed **32/32** tests, including successful login and the 11th-request throttle. After rebasing onto Preview `c996bc6`, `./scripts/Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~LocalAuthTests'` passed **35/35** isolated-SQL tests. Local tests do not verify Azure ingress, deployed HTTPS enforcement, or browser behavior; this is not an exhaustive SEC-03/05/12 audit. |
| E4 Transaction/audit integrity | [TransactionTests](../../backend.Tests/TransactionTests.cs), [HybridAuditTests](../../backend.Tests/HybridAuditTests.cs), [AuditTrailTests](../../backend.Tests/AuditTrailTests.cs), [IntegrityTests](../../backend.Tests/IntegrityTests.cs); API billing stale-preview/concurrent-payment and immutable-history cases. | Representative transaction, attribution cleanup, SQL-constraint and denied/rolled-back failure assertions reviewed. Not proof against a privileged DBA or every possible race. |
| E5 Files, exports and recovery | [Upload/download source](../../backend/Modules/Maintenance/WorkOrdersController.cs), [attachment SQL checks](../../backend.Tests/IntegrityTests.cs), [CSV export](../../backend/Modules/Communications/CommunicationsController.cs), API `DatabaseBackupRestoresOperationalDataAndAuditProtections`. | File signature/size/scope implementation and SQL size-check cases reviewed. Not a complete safe-upload suite, full-file decoder/metadata scrub, or hosted recovery drill. |
| E6 Scoped reads/cache/jobs | [Access](../../backend/Shared/Access.cs), [PermissionTests](../../backend.Tests/PermissionTests.cs), API `DashboardCacheInvalidatesAndStaysScopedToTheCaller`, `CacheInvalidatesAfterCommitButNotOnSaveOrRollback`, `NotificationCenterIsPaginatedAndReadActionsAreScopedToTheCaller`; [scheduled source](../../backend/Shared/ScheduledOperations.cs). | Existing representative coverage, not an all-endpoint authorization inventory, load test, or verification of every event/recipient policy. |
| E7 Setup identity/secrets | [MigrationSeedTests](../../backend.Tests/MigrationSeedTests.cs): `ProvisionedApplicationCanUseDataButCannotChangeSchemaOrImmutableHistory`; [Windows secret tests](../../scripts/Test-LocalSecrets.ps1); [initialization ADR](../adr/009-controlled-database-initialization.md). | Reviewed runtime CRUD/schema-denial assertions and documented DPAPI/ACL test contract. No live cloud SQL grants, key recovery or credential rotation performed. |
| E8 Delivery controls | [PR CI](../../.github/workflows/ci.yml), [publisher](../../.github/workflows/publish-images.yml), [scan policy](../operations/security-scanning.md), [release record](../releases/v0.2.0.md). | [SEC-11 head CI](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/49388708857) passed on `6af9d6a`: **309 backend/SQL, 169 frontend, 8 HTTP, 36 ARC-08** tests plus migration/scan/Windows gates. This is historical head evidence, not a full run on current Preview. [Preview image run](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/49548306486) passed on `1598640`; `release-ci` was skipped. Image/local smoke success does not prove deployment security. |
| E9 Safe input and output | [API tests](../../backend.Tests/ApiTests.cs) for MVC rejection without a write, literal SQL-backed search, plain-text JSON and spreadsheet-sensitive CSV; [repair browser scenarios](../../frontend/e2e/repair-management.spec.ts) for literal DOM text and matching fresh CSP nonces. | SEC-04 local check on 2026-12-16, based on Preview `399da09` (Main `d6d2cd4` compared): **5/5** focused SQL tests, **2/2** Chromium repair scenarios with locally built production-mode images and synthetic data, and enforced CSP plus `no-store` on **14/14** supported document routes. No hosted ingress or rich-text sanitizer was tested. |

The current integrated ARC-08 check also passed **37/37** tests and the checker
on `1598640`; **49 inherited success-schema gaps remain**, not completed
requirements. Historical run counts are not security coverage percentages.
Retain evidence at durable commit/run links and refresh it when artifacts expire.

SEC-08 supplemental local evidence before publication: the actual image builds
on Preview `0f488a6` passed, their all-severity scans detected zero secrets, and
a deliberately invalid key-shaped fixture was rejected without printing its
match. The 11 focused gate cases, root/nested Git/Docker checks and three
existing SQL credential/provisioning-preservation tests passed; the correct
non-shallow history scan reported no leaks. See the
[dated SEC-08 record](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/212#issuecomment-7743023361)
for exact image identities and limits. These are local results, not a hosted run
of this PR. Native Windows DPAPI execution was blocked by local signature
policy and was not bypassed; fresh hosted execution must be checked separately.
Publication hardening also rejects scalar/null scanner result and findings-list
shapes, rather than counting malformed valid JSON as clean; the focused gate
suite now covers 22 cases, including image-bound clean reports without an
optional results array. A real configuration-only synthetic fixture must also
be rejected; subsequent vulnerability-only scans must not emit secret context.
Empty/case-distinct-key JSON conversion failures use fixed diagnostics, and
present result objects require target metadata before they can be counted clean.
This is fail-closed validation, not a new threat
or acceptance of a residual risk.

## 7. Required review, residual-risk ownership and maintenance

Before calling SEC-01 complete, the maintainer must review this model with the
relevant backend, frontend, identity, database and deployment owners:

- Confirm the diagram matches the intended submission environment, especially
  actual hosted ingress, SQL identity, keys/secrets, logs and backup custody.
- Review every High residual, assign a named accountable owner in the relevant
  existing work item, and record remediation or explicit risk acceptance.
  No row here accepts a risk or marks another SEC item complete.
- For any claimed deployment mitigation, attach configuration/response/grant
  evidence for that environment without secrets or real resident data.
- Review pending gaps under SEC-03/04/05/06/07/08/09/10/12/13/14; the threat
  model tracks them, it does not absorb their implementation into this change.
- Record reviewer, date, exact model/source revision and decisions on
  [SEC-01](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/134)
  and its eventual PR. AI/source review is not human sign-off.

Update this model in the same change when adding/changing:

1. A route, role, identity mode, object relationship or audience: revisit
   F1-F6, S1, I1, E1 and the permission/denied-write tests.
2. Rich text, exports, attachments, lease PDFs, new personal fields or retention:
   revisit A3/A5, T1/T3, I2/I3 and the data dictionary/privacy note.
3. Public ingress, TLS/proxy trust, SQL/secret/key storage, replicas or backups:
   revisit B1-B6, S2, R2, D1/D2, E1 and the hosting/identity ADRs.
4. Worker delivery, external providers, caches or event payloads: add the new
   process/store/flow, revisit scope/duplication/rollback and resource bounds.
5. Dependency/build/publisher/registry authority: revisit B7/E2, exact artifact
   evidence, exceptions and separate Preview/Release identities.

Bump the model version, keep the threat IDs stable, add new IDs rather than
reusing removed ones, update affected evidence and record what changed.
Before final submission, include or link the final reviewed model commit in the
actual capstone hand-in and recheck changed boundaries and unresolved residuals.
Use the submission index/README, or its canonical release record if the team
uses a release as the hand-in; no separate document or per-PR weekly release is
required. The root [agent instructions](../../AGENTS.md#specs-and-architecture)
require this model-impact assessment on future PRs even after SEC-01 is Done.
Do not silently relabel this initial draft as the final accepted version.

### Completion gates and dependency direction

SEC-01 is the **reviewed, maintained model**, not implementation of every
mitigation it identifies. Closing all other SEC issues is not a blanket
prerequisite. An unresolved control must instead be accurately described,
linked to its follow-up and given a reviewed owner/disposition; it must not be
presented as implemented or accepted without evidence.

| Relationship | What must happen before the applicable SEC-01 completion claim |
| --- | --- |
| This PR and current baseline | Verify the diagram renders and links resolve; obtain human review of data flows, mitigation accuracy and residual-risk ownership/disposition; merge and verify the exact integrated model. A draft, green CI or merge alone does not satisfy "reviewed mitigations." |
| Other SEC remediation tasks | SEC-02 through SEC-14 consume this model's threats and update its evidence when controls change. Their open status alone does not block review of the current model, and approving this model does not complete them or approve their deployment risks. A reviewer may require a particular finding to be resolved before approving the model or releasing the application; record that decision explicitly rather than inventing a dependency. |
| ASVS self-assessment (SEC-15) | The assessment can reuse the asset/boundary/threat inventory, but must assess applicable ASVS items independently. Neither document substitutes for the other; no technical build dependency is introduced. |
| Hosted deployment / new architecture | Uninspected hosted controls remain conditional/out of the verified baseline. Before the model claims a hosted environment is covered, review that environment's actual boundaries and evidence and update the model. This does not require provisioning hosted infrastructure merely to review the existing local/demo baseline. |
| Final capstone hand-in | Include or link the final human-reviewed model revision in the actual capstone submission index/README, or canonical release record if that is the hand-in vehicle. Refresh changed boundaries and residuals first. This is a continuing final-deliverable obligation, not a requirement for an extra weekly release or separate submission document. |
| Baseline work-item closure / Done | After human review and merge, verify the integrated model, record reviewer/date/revision and decisions, and obtain explicit engineer closure approval. The engineer may mark the reviewed baseline Done while future PRs continue maintaining it; do not claim that the eventual final hand-in has already occurred. Unreviewed mitigations/residual dispositions cannot be waived by green CI or the maintenance instruction. |

| Version / date | Baseline / change | Review status |
| --- | --- | --- |
| 0.1 / 2026-12-15 | Initial M1-M7, runtime/setup and delivery model against Preview `1598640`; reuse SEC-11 integrated evidence and identify remaining boundary checks. Documentation only: no API, data model, runtime or ADR decision changes. | Human mitigation/residual-risk review pending; final submission version not yet selected. |
| 0.2 / 2026-12-15 | SEC-08 incremental review on refreshed Preview `10717ae`: document strengthened I3/E2 file-exclusion/scan controls and rotation procedure; preserve stable threat IDs, original evidence and residual owners. No app API, schema or runtime credential change. | SEC-08 control/runbook review and integrated verification pending; no risk acceptance or live rotation inferred. |
| 0.3 / 2026-12-16 | SEC-12 review against refreshed Preview `c996bc6` and Main `d6d2cd4`: retain the existing local-login limiter and record the SQL-backed allowed/throttled sign-in regression evidence. No API implementation, limiter configuration, schema, or ADR decision changed. | Human review pending; 35/35 focused local-auth tests passed on the rebased branch. No dedicated Microsoft challenge throttle or deployment verification is claimed. |

**DB-C09 follow-up (2026-12-15; E2, I3):** The optional
[hosted SQL probe](../operations/secrets-and-identity.md#hosted-sql-connectivity-check)
adds a connection from the publish workflow to hosted SQL. It uses
certificate-validated TLS and a temporary token file and queries metadata
and EF migration history, not application rows. The script limits its rule
to one globally routable IPv4 and trusts `api.ipify.org` to report the
correct runner address. If that service reports the wrong address, an
unintended host could reach SQL's network endpoint, but Entra authentication
and database grants still apply. An interrupted runner may leave the rule
until cleanup. The [mocked tests](../../scripts/hosted-sql-probe.test.sh) exercise
target isolation, rule cleanup and token cleanup. They do not prove hosted
authentication, data grants or cleanup after a runner loss. Deployment
owners must verify those controls in Preview before enabling the Production
probe. No risk acceptance is implied.

**OPS-C05 follow-up (2026-12-16; E2, I3, F7/F10/F11, B7):**
[Hosted CD](../operations/app-service-delivery.md) adds two paths from the
GitHub environment trust boundary: the runner obtains a SQL token for a
dedicated migrator and connects over certificate-validated TLS for EF
history and explicitly enabled, reviewed forward DDL; a separate deploy
identity updates App Service container configuration at its assigned apps
or slots. The registry publisher and temporary firewall authority remain
separate. One authorized workflow can request any identity bound to the
same environment; distinct identities do not isolate jobs in it.

| Threat / impact | Safeguard and evidence | Residual risk owner |
|---|---|---|
| E2: a compromised workflow changes the database or app configuration | Scope DDL to the matching database, admit the current ref before SQL and require write opt-in and exact EF history. Disposable SQL tests cover rejection without writes and forward apply/resume. | DB owner verifies runner federation, live grants, recovery and cleanup. Release captain owns deferred tag protection and admin-bypass controls; independent approval is configured but bypass remains possible. |
| E2: stale or mismatched images leave a broken mixed-version rollout | Verify digest pair, serialize each target, finish an admitted migration with its matching pair, and verify both serving build headers before smoke. Tests reject stale admission and old serving revisions even when HTTP is 200. | Deployment owner verifies real slot behavior, ingress, authenticated writes and any scaled-out instances; updates are not atomic. |
| I3: runner token or firewall rule outlives the job | Private read-only token mount and exact single-IP rule cleanup use separate migration and firewall credentials. Shell tests exercise token removal and rule namespaces. | Deployment owner checks for stale rules after runner interruption; SQL Entra authentication alone does not close the endpoint. |

These are local or mocked control checks, not evidence that hosted
deployment, schema writes, recovery, or release approval has run.

The App Service preflight checks authentication and configuration reads
before migration; it does not prove subsequent write access. After
successful SQL, the job still attempts the matching rollout if firewall
cleanup fails, so a failed run may have deployed. The deployment owner
verifies both serving builds and removes the exact stale rule if needed.

**Shared Basic hosting follow-up (2026-12-19, proposed; E2, F7/F11):**
Preview and Release keep separate GitHub approval and OIDC subjects but
share the target sites and SQL database. A compromised Preview workflow
could therefore change the same images/configuration and database used by
Release. A common deployment queue, verified digests, current-ref admission
and migration history checks reduce conflicting rollout risk; they do not
restore environment isolation. The release captain owns this budget trade-off
and the deployment owner must verify effective grants and hosted behavior.

**M2-04 follow-up (2026-12-20; I3, E2):** Native map links add a frontend unit
destination, not an API authorization grant. The route validates UUID syntax,
uses fixed workspace return destinations and reads only the selected building's
existing authorized map response. No unscoped lookup, personal history endpoint,
write capability, credential storage, upload/export or new external service is
introduced. Missing/private occupancy is not converted to Vacant; common areas
do not acquire apartment occupancy. React renders labels as text.

The new browser scenarios exercise manager/resident/technician detail visits,
scoped record-not-found, malformed IDs, hidden occupancy filters and a denied
cross-building map API request. Existing SQL-backed map authorization remains
the enforcement boundary. Human review must verify the navigation changes
against concurrent workspace work before integration. These are local synthetic
checks, not a claim of hosted authorization review or risk acceptance.
