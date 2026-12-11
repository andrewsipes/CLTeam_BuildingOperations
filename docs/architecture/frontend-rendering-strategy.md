# FE-C02: Frontend rendering strategy

- Status: Route inventory below reflects FE-C03; authenticated SSR changes below are proposals.
- Requirement: [FE-C02 (#88)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/88)
- Framework: [ADR 006: Next.js frontend baseline](../adr/006-nextjs-frontend.md)

## Current behavior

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
The other workspace screens are also available at their own paths: `/dashboard`,
`/properties`, `/map`, `/residents`, `/billing`, `/announcements`, `/audit`,
`/administration`, and `/settings`. They retain current client data loading.
Local sign-in and the server-side Microsoft challenge carry a fixed workspace
destination. Role-restricted screens show access denied without loading their
page data. Unknown paths and missing repairs have a not-found view; unexpected
rendering failures have a retryable error boundary.
The [browser API client](../../frontend/src/api.ts) fetches with `no-store`.
`/config.json`, `/api/*`, `/openapi/*`, and `/health/*` are request-time
handlers, not pages. Leave their response and authorization behavior unchanged.

## Proposed routes

The paths below are proposed targets. **SSR** means rendered on the server for
the current request. **CSR** means the browser renders the interactive screen
or widget. A prerendered shell contains no account, session, or deployment data.

| Screen today | Proposed path | Rendering and component boundary | Freshness and rationale |
|---|---|---|---|
| `/` | `/` | Request-time redirect to sign-in or dashboard once the server can determine the session. | Check the session per request; never cache the redirect across users. Preserve legacy hash links during routing work; only the browser can read the fragment. |
| `/sign-in` | `/sign-in` | Currently request-rendered for the CSP nonce. Prerender the public introduction and form shell only once the CSP can remain strict without a per-response nonce. A client component checks session state and submits or redirects. | Fetch deployment configuration and session state at runtime with `no-store`. A future shared shell must contain no user or deployment data. |
| `#dashboard` | `/dashboard` | Personalized SSR for role- and building-scoped counts and summaries. Client controls change the selected building and refresh. | Read authorized data per request with `no-store`; refresh after scope changes and relevant mutations. SSR puts the user's overview in the first response. |
| `#properties` | `/properties` | Render the page shell on the server; render the floor map and its equivalent list in an interactive client component. | Fetch authorized geometry, occupancy, and work-order indicators after building or floor changes. Refresh on relevant mutations and manual refresh; show loading, empty, and error states. The interactive map and list share the same scoped data. |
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
payments) server-confirmed.

Test each interaction with a delayed response: check the pending UI before
the request settles, then verify rollback, error visibility, and a successful
retry. Check that comment input is retained on failure and that duplicate
writes are blocked.

See the [FE-C03 local routing checklist](../testing/frontend-routing-smoke.md)
to verify direct access, role-aware navigation, sign-in, and error states.

- [ARC-05 (#206)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/206)
  is implemented in the current cookie-based flow: both sign-in modes use an
  HttpOnly, Secure, SameSite=Strict application cookie, and Entra tokens are
  handled server-side without storing them in the browser or session ticket.
  Protected SSR is still future work; it must validate the cookie per request
  and keep personalized responses out of shared caches. Neither a server shell
  nor hiding a client control replaces backend authorization.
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
