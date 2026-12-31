# FE-C02: Frontend rendering strategy

### PX-01 server-page amendment (2026-12-29)

This supersedes December 23 aggregation for statements, meters, tariffs and
billing runs. These tables and property inventory reuse the typed `Collection`
through `ServerRecords`, fetching only a selected page (25 by default; 50/100
available). The contact directory pages its selection options independently
for management/residents. Search/filter/sort changes reset page one; displayed
counts are server-filtered totals. Metadata dropdowns come from a separately
loaded/retryable scoped endpoint, never the current page. Date predicates and
signed balances remain backend-owned. Invalid ranges show an alert without a
misleading table/count. Row actions and dialogs are preserved.

Account/building/query/page/size identities invalidate old results and reject
late responses. Same-query revision refreshes retain rows to preserve dialog
opener focus; failures remain explicit. Mutation shrinkage recovers the last
valid page. Maps still read full geometry/status overlays and form choices;
the static property map no longer renders a duplicate all-row inventory.
Its independently paginated table preserves the original columns and unknown/
private occupancy semantics. Reading-history dialogs deliberately retain the
existing local collection and filters. No router, token storage, dependency,
deployment or authentication-authority change.
See the [contract and verification criteria](../specs/px-01-server-list-queries.md).

### PX-03 shared request validation (2026-12-30)

API-backed `ActionForm` controls validate before the pending fieldset is disabled.
Required/whitespace, length, format, declared bounds/patterns and numeric precision
use messages generated from the API's OpenAPI policy. Native constraint
attributes remain declarative inputs; `noValidate` suppresses browser bubbles.
Cross-field callbacks supplement these checks. Full DTO field paths preserve
array indexes; exact matching takes precedence over recognized request prefixes.
Unknown nested errors remain visible globally instead of marking unrelated fields.
Invalid submissions preserve drafts/files and focus the first rendered invalid
control. Editing clears old feedback; pending guards and same-origin CSRF transport
are unchanged. Email/phone checks preserve .NET's existing acceptance semantics.

The API remains the validation and authorization authority. The public message
dictionary introduces no submitted-value logging, browser storage, cache,
destination, service or persistent data. The reviewed data model/dictionary,
ERDs, indexes, query access patterns, normalization, transactions and pooling are
unaffected because no SQL or domain persistence behavior changes. Standard
request-error prose changes as documented in [API conventions](api-conventions.md);
the [PX-03 spec](../specs/px-03-consistent-validation.md) defines acceptance.
ADR 006 remains Proposed.

### Browser-fixture integration follow-up (2026-12-23)

The M5 browser workflow and month-end signature scenario each need Aurora's
unissued month. CI runs both, on separate disposable Compose fixtures, rather
than allowing one test's issued financial records to change the other's inputs.
Only the guarded CI project is recreated; retained local deployments are not
reset. This changes test isolation, not application deployment, API contracts,
data-model constraints, or the decisions in ADRs 002 and 006.

### Billing-only navigation follow-up (2026-12-23)

The engineer selected Billing & utilities only, not an application-wide
redesign. A top toolbar opens payment terms, billing-period inputs, new meters
and tariffs. Statement detail and meter management also use the shared native
dialog shell. The generated preview opens automatically in a wide dialog:
all unit totals, resolved dates and charge lines remain available through
expandable unit summaries and a detail search. Minimize/Escape retains that
preview in client memory; Review preview reopens it without recalculation.
Popup and toolbar issuance share the same confirmation, fingerprint request,
pending/duplicate-click guard and retry behavior. Building changes discard it;
edited inputs, saved terms/meters/tariffs/readings invalidate it.
Page shortcuts occupy their own full-width row below the action buttons, with
links wrapping within that row on narrow screens.

Statements show Unit, Issue date (UTC), Adjusted statement total, Outstanding
balance, Status and Details in that order. The API supplies the original run
timestamp and live signed balance; negative balances are explicitly labeled
as credits rather than unpaid charges. The list does not fetch every detail.
Inclusive From/To filters use statement/run issue dates (UTC), meter installation
dates, tariff effective dates and reading dates. Bounds are optional, intersect
search/facets across all loaded pages and reset pagination. Clear resets all
filters; reversed bounds show an error instead of misleading match counts.
Unknown historical dates are retained unfiltered and excluded only while date
bounds are active. Filters remain scoped in memory and reset on building changes.

Statements, meters, tariff history, billing runs and reading history have named,
keyboard-scrollable bounded table regions, sticky headers, search and applicable
select filters. The billing-local collection reuses `all()` and the typed,
account-scoped workspace cache to retrieve existing authorized pages sequentially
in batches of 100, then searches the complete loaded metadata set and displays
25 matching rows at a time. This is client-side filtering, not server search.
It increases initial metadata reads for large collections; it does not fetch
statement detail or photo bytes in bulk. Loading and later-page failures are
explicit rather than showing partial results as a complete or empty dataset.
Each collection can retry independently. Filters reset with building scope.

Dialogs preserve accessible naming, Tab containment, Escape/Close, body scroll
locking and opener focus. Pending writes cannot be dismissed. On small screens
the toolbar wraps in normal flow; tables and dialogs scroll within the viewport.
Existing separate reading View/Record permissions and atomic photo submissions
are retained. API routes, payloads, pagination contracts, SQL access paths,
schema and the reviewed data model/dictionary are unchanged. No new dependency,
browser storage, authentication authority or service is introduced.

Production browser validation also reproduced a transport race after early
oversized-upload rejection: the outer proxy reused a Next.js socket that was
closing, so an immediately following request could receive a 502/ECONNRESET.
That internal loopback hop now uses a fresh connection per request. This costs
an additional local TCP connection but avoids stale-socket reuse without
automatically replaying financial writes. The streaming API boundary, 413
contract and explicit user-driven issuance retries are unchanged. Repeated
oversized requests also exposed the streaming early-rejection race on the
upload itself. The public front door now bounds reading POST bodies to the
same 2,900,000-byte backend limit before forwarding: oversized Content-Length
and chunked bodies receive the same correlated 413, while remaining input is
drained without forwarding it. Accepted reading bodies are bounded in memory;
all other routes retain streaming. Backend scope and decoded-photo validation
remain authoritative.

### M5-02 reading modal and optional photo (2026-12-23)

The meter row has separate **View** and **Record** buttons for residents and
building managers. View opens only the paginated history and authorized photo
downloads; it never includes a recording form or photo chooser. Record opens
only the reading-entry form and optional photo chooser, without fetching or
displaying history. Read-only roles have View only. The two dialogs share the
same native dialog shell, but not their contents; there is no internal toggle
that combines them. Their identity includes both meter and action so a new
action cannot inherit a previous form draft.

Each dialog provides an accessible title, native
focus containment, Escape/Close, scroll locking and opener restoration. A pending
submission cannot be dismissed accidentally. Building changes unmount it;
reopening Record starts a clean form. View collections retain independent loading,
empty, forbidden/error/retry, populated and pagination behavior.

Optional PNG/JPEG selection uses the browser FileReader to send base64 in the
existing typed JSON/CSRF request, atomically with reading fields. Errors retain
the form/file and pending controls prevent duplicate clicks. The server remains
the content/size, unit ownership and period authority. History only includes
nullable media type; the existing authenticated blob download helper requests
private attachments on demand. No blob URL, secret or file is stored in browser
storage or shared workspace cache. No new route, framework or service is added.
This action separation does not change API paths, requests, responses, role
authorization, SQL schema/access paths or the data model/dictionary.

### Selected M5 prerequisite views (2026-12-22)

The existing client billing surface adds manager-only versioned payment terms,
required meter metadata/reading periods, and optional named per-run expenses.
Changing inputs or terms clears the pending preview; issue remains a deliberate
confirmed action. Original totals, adjusted totals, due date, payment history
and credit owed are separate facts. Unknown legacy receipt fields stay unknown;
calendar dates are not converted to recording timestamps. Adjustment reasons
and references render as React text, not HTML.

Statement forms are keyed by statement identity and use in-memory retry keys:
identical normalized inputs retain a key after a network error; changed inputs
get another key. Managers supply date/method/reference; residents see the local
fake-provider path; administrators receive no implicit mutation controls.
Existing shared async loading/error/retry, scoped collections and post-commit
cache invalidation are reused. Building changes discard prior selections,
expenses and preview. No payment credentials, retry state in browser storage,
new framework, route, SSR authority or external payment network is introduced.
The API rechecks all authorization and financial invariants.

### M3-08 signed lease attachments (2026-12-29)

The existing lease lists, unit history and direct lease page reuse one
client-side disclosure. It requests authorized, uncached metadata only
when opened and separates loading, empty, error/retry and download states.
The manager upload uses the existing same-origin multipart/CSRF transport;
the form warns against real leases or personal data. Non-field upload errors
remain visible while the disclosure refreshes attachment availability. The
file picker stays mounted during that refresh for the same lease and API
so a manager can retry without choosing the file again. The download is
an attachment, not an inline viewer. No route or server
rendering strategy changes.

### M2-07 complete unit page (2026-12-21)

The M3-05 follow-up adds a building-staff date lookup beside the existing
history list. It only fetches after submission and uses typed paging with
independent loading, error/retry, empty and populated states. Different dates
or units do not retain previous roster results. Resubmitting the same date
also starts a fresh read from page one. A polite status reports loading and
the resulting page and count, including zero. Roster pager buttons remain
mounted and focusable during page loads, without keeping previous rows visible;
unavailable controls do not trigger requests. Named roster reads bypass
workspace caching; authorization stays in the API. The unit route and
resident/technician views are unchanged.

The existing dynamic `/map/[id]?buildingId=...` shell now loads a typed,
unit-scoped summary rather than the whole map. After summary authorization,
independent paginated collections load work, meters/readings, statements and
recorded period history. Each has loading, empty, error/retry and populated
states; summary 403/404 and section restrictions remain distinct. Request
identities include account transport, building, unit and mutation revision;
scope changes clear old data and late responses cannot overwrite a new scope.
Expanding meter history reuses the existing reading endpoint and pagination.
Lease, reading, retirement, billing-period, due-date and history calendar dates
are displayed as ISO dates without timezone conversion. Actual issued/work
timestamps retain localized time display.

Normal map activation retains the previously requested modal summary and its
filters. An accessible **Open full unit details** link opens the complete page;
Tab/Shift+Tab wrap across both Close and the link, and Escape still restores
the opener. Modified clicks retain direct unit links. Existing sign-in return,
direct navigation and refresh behavior are retained. The API, not permission
flags or hidden controls, authorizes every independently requested section.
No new storage, framework, dependency, SSR authentication or polling is added.

### M2-04 reversible unit removal (2026-12-21)

The existing client floor editor adds an options-first Restore removed unit
dialog using the typed, paginated units endpoint. Loading, error/retry, empty
and populated states are distinct. Selection identifies the retained record
by ID, and restoration remains a local draft until the atomic floor Save.
Cancel performs no restore/delete write. History optionally loads removed
units without adding them to active work/assignment selectors; archived
history hides lease and ownership/occupancy mutation controls. Repair detail
uses the API's unitArchived flag to hide management controls. The API remains
the authority and rejects stale or archived writes even from another tab.
Core size fields are absent for structural stairs/elevators and read-only
for matching legacy common areas. No browser-storage authority or new route
is introduced.

- Status: Route inventory below reflects FE-C03; authenticated SSR changes below are proposals.
- Requirement: [FE-C02 (#88)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/88)
- Framework: [ADR 006: Next.js frontend baseline](../adr/006-nextjs-frontend.md)

## Current behavior

**M2-04 floor-wide draft (2026-12-21, supersedes per-object saving below):**
Edit mode owns one local draft for every object on the selected floor.
Selection never saves, cancels or prompts. Save sends a single typed atomic
floor request; Cancel restores the entire floor. Floor changes/Finish editing
ask only when the floor is dirty. Additions and unit/feature removals are staged;
an incomplete new unit can be removed without losing other edits. Off-selection
errors still disable Save and show feedback. Failed saves retain all values
and original versions; clean refreshes accept authoritative geometry, while
dirty refreshes do not silently overwrite the draft.
One wrapping Layout toolbar groups object creation/deletion, canvas sizing,
snapping and selection using native keyboard controls (not an ARIA toolbar
with missing arrow-key behavior). Saved-unit deletion is confirmed and staged;
unused-unit authorization/history checks remain server-side.
Structural creation uses a native modal dialog for kind/label/rotation/size,
then adds the completed object to the existing floor draft. Native modal focus
containment and Escape/Cancel restore the opener without losing floor edits.
Creation fields are shared with the selected-object editor.
Creation-only stairs/elevator presets use 90 by 80 layout units (the confirmed
Floor 1 reference). Untouched size fields follow the selected kind's preset;
customized fields are preserved. Existing draft/saved-object editing does not
reapply presets or rewrite persisted geometry.
Shared tooltip content uses bold labels and separate occupancy/maintenance rows
in normal and edit mode, preserving role-filtered status and existing portal,
hover, focus and dismissal behavior. Missing values are not invented.

The editable SVG has a fixed-height canvas and a session-stable viewBox.
Pointer-down freezes its inverse screen transform; selection, feedback and
pointer release cannot refit it. Fit floor/More canvas space explicitly resize
the view, and adding an object expands the canvas to contain it. A visible
10-unit grid, non-scaling borders and invalid-object outlines clarify boundaries.
Drag snaps to nearby grid/object edges within six screen pixels; Alt bypasses
snapping. Numeric fields and keyboard increments remain exact. Pointer cancel
restores pre-gesture geometry/dirty state. Stable keyed SVG ordering preserves
focus. The shared ActionForm reports pending synchronously before its React
transition, preventing competing edits/scope changes throughout the batch save.
The API remains the authority for access, conflicts and final geometry.
No browser-storage persistence, new service boundary or real-time push is added;
ADR 006 remains proposed and unchanged.

**M2-04 in-map unit creation (2026-12-20):** Edit floor layout now includes
Add unit. It reuses Properties' unit-classification fields, the typed creation
endpoint and standard form errors. A local draft appears in the same SVG and
is draggable/keyboard-positionable; no creation occurs before explicit Save.
The returned unit remains selected and visible while the map refresh is pending,
without duplicate drawings. Later saves use its rowversion and geometry-only
endpoint. Cancel and failed-save behavior preserve the existing draft contract.
Both entry points use Administrator or exact-building BuildingManager visibility;
the API independently enforces those grants. No schema, route, authentication,
deployment architecture, browser-storage authority or service boundary changes.

**M2-04 shared-layout editor (2026-12-20, latest review):** `/map` offers
administrator or assigned-manager in-place editing of its standard map; the separate Properties
placement editor is superseded. The shared map shell retains its horizontal
legend and floor controls and hosts one editable drawing for the selected floor.
Normal and editable unit drawings share the same renderer, status colors and
labels. The selected floor and rendering scale carry across modes. Status
filters temporarily show all objects during editing, then resume their prior value.
The standalone desktop map uses 85% width and a 20rem height cap; small screens
retain full width. This does not shrink or rewrite stored geometry.
Drag, keyboard arrows and exact numeric controls edit a local draft; only Save
writes the building-scoped versioned API. This local draft is not browser
storage or a user-specific saved layout. All map consumers render the database
feature collection. Corridors/walls sit below Units; stairs/elevators sit
above. Saved full-floor bounds remain stable under status filters.
Door-removal refinement (2026-12-20): doors are no longer supported in viewing
maps, placement previews or feature choices. The API/model and seed also omit
them; a follow-up migration removes previously stored door-feature rows.
The Map entry point and editor appear for administrators and the target building's manager;
API enforcement remains independent of UI visibility. Neither real-time push
nor the separate auto-refresh backlog is introduced.
Editor interaction correction (2026-12-20): a first pointer gesture selects
and moves any unit or structural feature; the root SVG remains mounted across
selection so pointer capture is retained. An empty new-feature draft no longer
covers existing objects. Hover and keyboard focus expose an adjacent, viewport-
bounded details tooltip in the placement preview; Escape dismisses it.
Focused objects can be selected and moved with the keyboard. Unsaved-selection
confirmation, explicit Save/Cancel, versioned writes and role checks remain.
Pointer movement also establishes hover when scrolling or rendering places an
object beneath the pointer without a new enter event; it does not undo Escape
dismissal. Selecting a structural feature preserves keyboard focus even when
the feature moves to the selected drawing layer.
This correction changes no API, database schema, cache, authentication or
deployment boundary; the data model and dictionary remain accurate.
The map read retains successfully loaded data during same-building refresh so a
successful Save does not unmount Edit mode. Account/building changes still
invalidate the scoped cache, and changing buildings remounts the map. Finish
editing and floor changes protect unsaved drafts; pending writes disable those
controls. Backend authorization and rowversion checks remain authoritative.

[`/`](../../frontend/src/app/page.tsx),
[`/sign-in`](../../frontend/src/app/sign-in/page.tsx),
[`/notifications`](../../frontend/src/app/notifications/page.tsx), and
[`/work-orders`](../../frontend/src/app/work-orders/page.tsx) render a shell
at request time so the existing Content Security Policy can supply a per-response nonce.
The [client workspace](../../frontend/src/App.tsx) checks the session before
switching between these routes, preserving existing `/#...` bookmarks.
The inbox and maintenance list have dedicated routes with client-side session
checks and data loading. `/#notifications` and `/#work-orders` still work.
[`/work-orders/[id]`](../../frontend/src/app/work-orders/[id]/page.tsx) uses
the same request-time shell and browser data loading as the maintenance list.
Both legacy repair bookmarks still work. Links from the maintenance list
carry the selected building as a navigation hint, not an authorization grant.
Lease reminders link to `/residents?leaseId={id}` in the existing workspace
shell. After session initialization, the browser resolves the authorized
lease by ID and saves its building as the workspace selection, so returning
to the building's lease list retains the authorized scope. Missing or inaccessible
leases show not found; unexpected errors offer a retry. The inbox selection
does not determine the target. Local and Microsoft sign-in preserve the
validated lease ID as a return hint without granting resource access.
The other workspace screens are also available at their own paths: `/dashboard`,
`/properties`, `/map`, `/residents`, `/billing`, `/announcements`, `/audit`,
`/administration`, and `/settings`. They retain current client data loading.
Local sign-in and the server-side Microsoft challenge carry a fixed workspace
destination. Role-restricted screens show access denied without loading their
page data. Unknown paths and missing repairs have a not-found view; unexpected
rendering failures have a retryable error boundary.
The [browser API client](../../frontend/src/api.ts) fetches with `no-store`.
M1-03 administration uses two server-filtered contact directories and an on-demand
selected-person read rather than downloading unrelated account records.
The modules stack vertically with Management first.
Each group has a top search box, independent retry and an all-matches contact
dropdown with separate View/Edit buttons. Selection alone does not fetch details;
View opens details and Edit opens the form directly in the same modal shell.
Search changes clear only their module's choice. Pending/failed reads and
removed selections disable the actions rather than targeting stale results.
Contact/account/role actions appear only for the selected person; reads refresh
after confirmed mutations. A top-level Add a contact button opens a creation
dialog; existing contacts open in a native modal dialog, with role editing
inside that same dialog. Native modal background inertness is supplemented by
explicit Tab/Shift+Tab boundary wrapping; lifecycle cleanup restores scrolling
and opener focus.
There are no visible paging controls. The existing typed all-pages reader loads
matching API batches of 100 before enabling selection; a later-batch failure is
an error rather than a partial successful list. No cache or routing change.
The edit dialog offers confirmed, versioned logical deletion; it disables
self-deletion by person ID and blocks concurrent save/delete, repeat submission,
and dismissal while pending. Success closes the dialog and refreshes both groups;
failure preserves the draft. The backend independently enforces self-protection,
retains history, disables login and revokes sessions in one transaction. See the
updated [data model](data-model.md), [dictionary](data-dictionary.md), and
[API contract](api-conventions.md#m1-03-person-contracts-2026-12-14).
Directory membership is derived from existing grants,
ownerships and household members, not cached in a new table or permission role.
Selection changes discard obsolete read results and unmount the previous editor.
See the [identity contract](../specs/m1-identity-and-sessions.md#m1-03-selected-contact-administration-2026-12-15).
`/config.json`, `/api/*`, `/openapi/*`, and `/health/*` are request-time
handlers, not pages. Preserve upstream response and authorization behavior.
The [SEC-11 boundary contract](api-conventions.md#authentication-and-frontend-boundaries-sec-11-2026-12-14)
adds safe correlated ProblemDetails for frontend-generated errors without changing
rendering, session handling, data access, or the boundaries in ADR 006.

The resident dashboard fetches [self-profile contact details](api-conventions.md#sec-13-self-service-contact-details)
in the browser, separately from session bootstrap and building summaries. The
response is not shared or stored in the workspace read cache or browser storage.
The existing profile widget handles loading, failure, and refresh without
replacing role information or the rest of the dashboard. No rendering or
hosting decision in ADR 006 changes.

### SEC-04: Plain-text output and Content Security Policy

[SEC-04 (#135)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/135)
does not add a rich-text surface. Repair descriptions, comments, staff notes,
and announcement bodies are length-validated strings, not HTML or Markdown.
Angle brackets and ampersands are preserved as text; React encodes them when
rendering. The allowed set of rich-text elements and attributes is empty
because these fields are never parsed as markup. This is not a sanitizer.
If formatted content is introduced, define an explicit server-side element,
attribute, and URL allowlist and test it before rendering any rich content.

The [Next proxy](../../frontend/src/proxy.ts) sends an **enforcing** CSP on the
landing, sign-in, and workspace document routes, including direct repair
details. The policy matches the nonce Next uses on framework scripts, changes
on each response, and marks matching responses `no-store`. Production does
not allow `unsafe-inline` or `unsafe-eval` scripts. Do not assume the same
policy covers unlisted framework fallback documents, static files, API route
handlers or a hosted ingress. Any new screen must maintain its document-level
CSP; deployed HTTPS and edge headers are tracked separately in [SEC-06 (#211)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/211).

The [repair browser scenarios](../../frontend/e2e/repair-management.spec.ts)
submit ordinary text containing literal markup through the actual form and
reload the persisted repair. The browser verifies the same text is visible,
no formatting element was created, the document has an enforced policy, and
the HTML script nonces match a different header nonce on each full request.
The [SQL-backed API cases](../../backend.Tests/ApiTests.cs) cover invalid
input, persisted JSON text, literal title search and escaped CSV output.

## Proposed routes

The paths below are proposed targets. **SSR** means rendered on the server for
the current request. **CSR** means the browser renders the interactive screen
or widget. A prerendered shell contains no account, session, or deployment data.

| Screen today | Proposed path | Rendering and component boundary | Freshness and rationale |
|---|---|---|---|
| `/` | `/` | Request-time redirect to sign-in or dashboard once the server can determine the session. | Check the session per request; never cache the redirect across users. Preserve legacy hash links during routing work; only the browser can read the fragment. |
| `/sign-in` | `/sign-in` | Currently request-rendered for the CSP nonce. Prerender the public introduction and form shell only once the CSP can remain strict without a per-response nonce. A client component checks session state and submits or redirects. | Fetch deployment configuration and session state at runtime with `no-store`. A future shared shell must contain no user or deployment data. |
| `#dashboard` | `/dashboard` | Personalized SSR for role- and building-scoped counts and summaries. Client controls change the selected building and refresh. | Read authorized data per request with `no-store`; refresh after scope changes and relevant mutations. SSR puts the user's overview in the first response. |
| `#properties` | `/properties` | Request-rendered shell; the client shows the floor map and inventory table from the same scoped response. | Select a building to load its inventory. Show loading, empty, error with retry, or populated results. Retry uses the existing workspace refresh so inventory and its dependent controls reload together. |
| `/work-orders` or `#work-orders` | `/work-orders` | Request-rendered shell with a client session check; CSR for the filters, pagination, list results, and repair form. | Read current results on filter, page, or building changes and refresh after mutations. Interactive filters don't need to rerender the whole page. |
| `/work-orders/[id]` or `#work-orders/[id]` | `/work-orders/[id]` | Request-time shell and client session check today; authenticated detail SSR is future work. Client controls handle transitions, notes, uploads, and downloads. | Read by ID in the active workspace scope and refresh after edits. The API authorizes details and staff notes separately. |
| `#residents` | `/residents` | Protected server-rendered frame with client lists, filters, and forms for residency and leases. | No shared cache; refetch on scope, page, and mutation changes because occupancy affects other workflows. |
| `#billing` | `/billing` | Protected server-rendered frame; CSR for readings, tariffs, statement detail, and billing preview or payment forms. | Fetch scoped records when selection changes. Refresh balances after confirmed mutations; invalidate a billing preview when its inputs change. Do not cache balances or previews across users. |
| `#announcements` | `/announcements` | Request-time SSR for the visible announcements; client controls for filters and management actions. | Read current audience and publication status from the API per request. Refresh after mutations; avoid shared caching because targeting and expiry vary. |
| `/notifications` or `#notifications` | `/notifications` | Request-rendered shell with a client session check; CSR for the inbox, unread state, and mark-read actions. | Read through the session-scoped cache and refresh after mutations or manual refresh. Live updates are separate work. |
| `#administration` | `/administration` | Protected server-rendered frame; CSR for directory search, account forms, and role grants. | Read current scoped data on demand and after changes. Never share administrative data in a frontend cache. |
| `#audit` | `/audit` | Protected server-rendered frame; CSR for scoped filters and pagination. Downloads remain authorized API requests. | Query on filter, page, or building changes. Generate exports on request. |
| `#settings` | `/settings` | Request-rendered shell; the client loads SLA policies and the maintenance/utility catalog separately. | Each list shows loading, empty, error with resource-specific retry, or populated results. A save refreshes the workspace as before. The API still authorizes reads and writes. |

## Implementation and verification

### FE-C09: Responsive role flows

[FE-C09 (#94)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/94)
reuses the signature browser suite for the viewport checks below. Each flow
checks for page-level horizontal overflow. Wide tables can still scroll
within their containers; the technician test reaches and taps the queue's
action without widening the document.

| Roles | Viewport (CSS px) | Representative browser evidence |
|---|---|---|
| Resident, technician | 360 × 800, touch enabled | Scoped floor map, repair report and closure, assigned-work queue action, simulated payment and zero balance |
| Manager | 768 × 1024 and 1440 × 900 | Repair assignment at tablet width, billing preview and reachable issuance control at both widths |
| Administrator | 768 × 1024 and 1440 × 900 | People directory and contact dialog; cancel returns focus to the opener |

PR CI and published-image verification retain synthetic screenshots from the
same suite. These checks cover representative Chromium flows at the stated
widths, not a physical-device matrix or the separate FE-C08 accessibility audit.

Local Playwright evidence: [resident repair closure](../testing/evidence/fe-c09/resident-phone.png)
and [technician queue](../testing/evidence/fe-c09/technician-phone.png) on phone;
manager billing on [tablet](../testing/evidence/fe-c09/manager-tablet.png) and
[desktop](../testing/evidence/fe-c09/manager-desktop.png); administrator contact
dialog on [tablet](../testing/evidence/fe-c09/administrator-tablet.png) and
[desktop](../testing/evidence/fe-c09/administrator-desktop.png).

### FE-C10: Recover from frontend and API failures

[FE-C10 (#95)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/95)
reuses the existing route error boundary. Its retry clears workspace reads
before refetching the route so a cached response cannot repeat the same
render failure. This does not change the cache's normal scope or lifetime.
If runtime configuration or the initial session check fails, retry the
connection in place before showing sign-in. A paginated collection can retry its failed
read without changing the route, building, filters, or page. A failed
read remains distinct from an empty result, and retry never resubmits a
write. The inbox uses the API and scheduled delivery; there is no realtime
browser connection to reconnect. Use the existing inbox refresh to fetch
new notifications, and add reconnect and fallback evidence if a realtime
channel is introduced later.

Synthetic Playwright evidence from the production frontend:
sign-in [outage](../testing/evidence/fe-c10/sign-in-failed.png) and
[recovery](../testing/evidence/fe-c10/sign-in-recovered.png);
inbox [outage](../testing/evidence/fe-c10/inbox-failed.png) and
[recovery](../testing/evidence/fe-c10/inbox-recovered.png);
floor-map [route fallback](../testing/evidence/fe-c10/route-failed.png) and
[recovery](../testing/evidence/fe-c10/route-recovered.png).

### FE-C06: Optimistic interactions

[FE-C06 (#92)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/92)
applies to single-notification read/unread and public repair comments. Show
the updated inbox row or pending comment immediately, prevent duplicate
submits while saving, and restore the last confirmed state with a visible
error on failure. Keep the comment draft so it can be corrected; if the
network outcome is uncertain, refresh the repair before resubmitting to
avoid duplicates. On success, revalidate from the API. The unread badge
remains server-confirmed so a row update does not guess the account-wide
count across pages.

The [maintenance](../specs/m4-maintenance-lifecycle.md) and
[notifications](../specs/m6-announcements-and-notifications.md) API contracts
and data model stay unchanged. Pending changes are temporary React state,
not shared cache entries. Keep mark-all-read, private staff notes, repair
lifecycle changes, and financial actions (including billing issuance and
payments) server-confirmed. Bulk updates affect records beyond the visible
page; private notes and lifecycle changes depend on server authorization
and workflow rules; financial actions should not appear complete until the
server confirms the resulting records and balances.

Test each interaction with a delayed response: check the pending UI before
the request settles, then verify rollback, error visibility, and a successful
retry. Check that comment input is retained on failure and that duplicate
writes are blocked.

Synthetic browser evidence: notification
[pending](../images/fe-c06-inbox-pending.png) and
[rolled back](../images/fe-c06-inbox-rollback.png); public repair comment
[pending](../images/fe-c06-comment-pending.png) and
[rolled back with draft retained](../images/fe-c06-comment-rollback.png).

### FE-C04 existing view audit

#### PX-02 lookup-state follow-up (2026-12-25)

[PX-02 (#196)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/196)
requires every data view to handle loading, empty, error and success.
This follow-up reuses the existing FE-C04 collection, dashboard and detail
states below. Each independently loaded person, resident, household and
occupancy-lease selector now identifies pending or failed reads in its option,
and shows an empty prompt only for a successful empty result. Failed choices
offer workspace refresh without submitting a form. The floor creation and
legacy floor-edit selectors likewise distinguish pending, failure, empty and
populated geometry; the layout-choice section has its own status, alert and
refresh control. Existing unit choices retain their four-state behavior.

The [verification record](../testing/px-02-data-view-states.md) distinguishes
the source audit of all existing view families from browser coverage of the
changed lookups and a representative shared collection. It preserves the
historical FE-C04 evidence below rather than treating it as a fresh test run.

No route, rendering boundary, framework, API request/response, permission,
cache policy, database schema or SQL access path changes. Existing successful
forms and newly created household choices remain available. Backend
authorization still governs every request; a lookup failure is not an empty
dataset, scope selection, access denial or missing-resource result. The
[Next.js ADR](../adr/006-nextjs-frontend.md) remains Proposed and unchanged.
The [property](../specs/m2-properties-and-floor-maps.md) and
[occupancy](../specs/m3-occupancy-and-leases.md) workflows, API conventions,
data model/dictionary and threat-model boundaries remain accurate; this is
feedback within existing authorized reads, with no new data or destination.

Baseline: `preview` at `cd88715`, plus the Properties and view-state
follow-up. This checks data-backed views and independently loaded options,
not new workflows, authorization rules, or persistence.

| Existing view | State handling checked |
|---|---|
| Workspace startup, `/`, `/sign-in` | Configuration and session checks show connecting or an error. For a signed-in workspace, building loading, lookup failure with retry, and no assignments are distinct. Signed-out and denied routes are not empty results. |
| `/dashboard` | Role summaries, queues, map widgets, and notifications distinguish loading and error from valid zero/empty data. No saved layout uses the default layout; a failed read does not overwrite that preference. Layout requests use the typed API. |
| `/properties`, `/map` | Building selection is distinct from an empty inventory. Loading, error, and successful geometry use the existing scoped map request; an empty map shows floor/unit messages rather than an empty table. |
| `/work-orders`, `/work-orders/[id]` | Paginated queue states and report choices are separate. A failed detail load offers retry; denied or missing repairs use their route states. A loaded repair describes empty history, comments, notes, and attachments. |
| `/residents` | Collections cover people, residents, and leases. Unit and household choices distinguish pending or failed reads from a successful empty result; lease and occupancy histories start after unit selection. |
| `/billing` | Lists use the shared collection states; utility choices and missing statement lines are explicit. Statement-detail retry does not resubmit payments. Preview and issuance keep their existing validation and pending/error feedback. |
| `/announcements`, `/notifications` | Both lists use the shared collection states. Announcement floor options report loading, failure, and empty results. Inbox visual evidence captures all four states with synthetic data. |
| `/administration`, `/audit`, `/settings` | Account, grant, and audit lists have distinct states; people and audit filter lookups distinguish empty choices from failure. Settings lists retain independent retry and existing admin/manager permissions. |

Follow-up on `preview` at `bf98184`: the standalone floor map retries failed
reads through workspace refresh. The technician's assigned-work map reports
pending assignments even after geometry has loaded. Person and resident form
choices display an empty option only after their respective reads succeed
with no results. These changes do not alter the API, cache, or role checks.
Playwright evidence with synthetic data:
[empty resident choices](../images/fe-c04-residents-empty-choices.png),
[pending technician assignments](../images/fe-c04-technician-map-pending.png),
and [floor map failure](../images/fe-c04-floor-map-retry.png) followed by
[successful retry](../images/fe-c04-floor-map-recovered.png).

Synthetic browser evidence: Properties inventory
[loading](../images/fe-c04-properties-loading.png),
[empty](../images/fe-c04-properties-empty.png),
[error with retry](../images/fe-c04-properties-error.png), and
[populated](../images/fe-c04-properties-populated.png); repair details with
[empty history and attachments](../images/fe-c04-repair-empty-sections.png).
The inbox evidence below covers the shared collection states. Repeat the
relevant cases when touching an audited view. The frontend cache and API
authorization rules are unchanged by this follow-up.

See the [FE-C03 local routing checklist](../testing/frontend-routing-smoke.md)
to verify direct access, role-aware navigation, sign-in, and error states.

- [ARC-05 (#206)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/206)
  is implemented in the current cookie-based flow: both sign-in modes use an
  HttpOnly, Secure, SameSite=Strict application cookie, and Entra tokens are
  handled server-side without storing them in the browser or session ticket.
  Protected SSR is still future work; it must validate the cookie per request
  and keep personalized responses out of shared caches. Neither a server shell
  nor hiding a client control replaces backend authorization.
- Local Compose serves the browser-facing frontend at HTTP on loopback and the
  API over HTTP on its private Compose network, with an HTTP loopback host port
  for direct development calls. The same-origin proxy reads
  `BACKEND_BASE_URL`; Compose points it to `http://backend:8080`, while
  host-run development defaults to `http://localhost:8080`. PaaS deployments
  terminate public TLS at the platform edge and configure the backend origin
  explicitly to the backend App Service's HTTPS origin. Local browsers must
  use `localhost`; the Secure session cookie and antiforgery validation remain.
  Only opted-in Local Development uses a separate CSRF cookie on HTTP.
  Verify Entra callbacks at a deployed HTTPS origin. This changes transport,
  not rendering or data access.
- Start with ordinary SSR for the dashboard. Streaming SSR is not a baseline
  requirement for every route. Measure it for independent dashboard widgets
  under [FE-A01 (#160)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/160);
  never stream protected data before checking access.
- [FE-C03 (#89)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/89)
  owns route structure and navigation. [FE-C04 (#90)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/90)
  owns the typed API client and revalidation implementation.
- The [typed workspace client](../../frontend/src/workspace-api.ts) derives
  methods, paths, request bodies, and documented responses from
  [generated OpenAPI types](../../frontend/src/generated/openapi.ts), over the
  existing same-origin cookie transport. Explicit response models cover
  endpoints whose OpenAPI success response has no schema, such as repair
  lists. The [frontend guide](../../frontend/README.md#update-the-generated-api-client)
  documents regeneration; CI checks that generated types are current.
- The workspace layout caches successful JSON reads in memory only, scoped to
  the API-confirmed account, role grants, and accessible buildings. The full
  request path includes the resource scope, filters, and page. Concurrent reads
  of the same URL are coalesced; entries older than 30 seconds are fetched on
  the next read. Explicit refresh and successful writes invalidate cached reads;
  a failed read is not cached. Sign-out, expiry and scope changes discard the
  cache. Session and access bootstrap, downloads, and writes are not cached.
  HTTP requests still use `no-store`, and nothing is added to browser storage.
  The resident contact widget bypasses the cache for both account verification
  and contact reads. It clears on tab/session changes (or window blur if
  cross-tab messaging is unavailable) and rechecks before rendering. The API
  binds the contact request to the account expected by the widget even if
  the shared session cookie switches again during the surrounding reads.
- Paginated collections show loading, populated, empty, and error states.
  The inbox demonstrates all four with synthetic data:
  [loading](../images/fe-c04-inbox-loading.png),
  [populated](../images/fe-c04-inbox-populated.png),
  [empty](../images/fe-c04-inbox-empty.png), and
  [error with retry](../images/fe-c04-inbox-error.png).
- When implemented, verify build output identifies the public shell as
  prerendered; compare server responses for two differently scoped accounts on
  the dashboard; and verify the map and its list remain in sync on scope changes
  and refresh. This PR records the strategy, not those runtime results.

### M2-04 route extension (2026-12-20)

The standalone floor map is an interactive client view inside the existing
dynamic, authenticated workspace. Native SVG links navigate to the dynamic
`/map/[id]` frontend route with the selected building. The route uses the existing
App/role/building bootstrap and the same typed, scoped `/buildings/{id}/map`
read as the map, not a new map-data API or unscoped unit lookup. Sign-in carries a
validated unit ID and fixed `map` destination; the existing Microsoft challenge
endpoint validates the optional unit parameter and preserves that destination.
There is no arbitrary return URL.

Only the interactive view receives floor/status controls and focusable links.
Embedded dashboard and staff inventory maps keep their image semantics. Filters
preserve full-floor coordinates; current response values drive geometry, labels,
tooltips and details. No polling, persistent browser storage, cache policy,
service boundary or delivery change is introduced. The existing ERD and data
dictionary remain accurate: no columns, relationships, constraints or access
patterns outside the existing authorized map read are added.

Review refinement (2026-12-20): normal map activation now opens a native modal
dialog, retaining filters and the current URL. The direct unit route remains a
bookmark/modified-click fallback. Both reuse the same read-only detail fields
and scoped map response; no new API, storage, cache or authorization boundary is
introduced. A separate visual legend shares the drawing's palette. Hover
tooltips render in a body portal with fixed, viewport-clamped positioning;
keyboard tooltips anchor to the focused SVG unit. Native dialog modality, focus
restoration and scroll locking follow the existing contact-dialog pattern.
The previously assessed data model, dictionary and threat boundaries are
unchanged by this presentation-only refinement.
