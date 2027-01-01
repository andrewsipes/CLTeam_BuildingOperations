# ADR 006: Next.js frontend baseline

> PX-01 amendment (2026-12-29): units, the contact directory and the four
> billing tables now request a single authorized server page with optional
> search, filters and stable sorting. Billing dropdowns use separately scoped
> metadata, not values from the current page. Full map geometry, form choices
> and reading-history local filtering retain their existing read contracts.
> This supersedes browser aggregation for the four tables in the December 23
> note, without changing framework, persistent storage, write authority or
> accepting this Proposed ADR. See the [PX-01 spec](../specs/px-01-server-list-queries.md).

> PX-03 (2026-12-30): shared client forms validate rendered controls using the
> API's generated public message policy before sending requests. Full-path field
> errors retain array indexes and unmapped feedback remains visible. The API
> remains authoritative; no storage, service, dependency or transport boundary
> changes. See the [rendering strategy](../architecture/frontend-rendering-strategy.md)
> and [PX-03 scope](../specs/px-03-consistent-validation.md). This ADR remains Proposed.

> M3-08 (2026-12-29): lease surfaces use an on-demand private metadata read
> and existing same-origin multipart/CSRF and download transport. They do not
> render PDF contents or cache document metadata. The browser/API authority
> split and Proposed status are unchanged.

> Billing navigation follow-up (2026-12-23): Billing & utilities now uses a
> top action toolbar, scoped searchable/scrollable collections and shared native
> client dialogs. Billing previews can be minimized/reopened and issued from
> their popup or toolbar with the same confirmed typed request. Existing
> authorized API pages are aggregated in browser memory for complete local
> filtering; no server-search contract or persistence change. The rendering
> strategy records loading, access/error, scope and performance trade-offs.
> This does not redesign other modules or accept this Proposed ADR.

> M5-02 validation follow-up (2026-12-23): reading history moves into a native
> client dialog using the existing collection pattern and typed API. A separate
> Record button/dialog contains the reading form and optional photo chooser for
> every permitted writer (residents and building managers); View never contains
> that form. Both actions reuse the same accessible dialog shell.
> Optional photo bytes stay in the current form until submitted and private
> downloads use existing authenticated transport. No new route, framework,
> storage authority or authentication boundary. This ADR remains Proposed.

> M2-07 implementation note (2026-12-21): the existing unit route reads typed
> backend unit projections with independently paginated domain sections, not
> a full-map download. The existing modal adds a full-page link. Account/scope
> isolation, browser-memory caching and API authorization stay within the
> current boundary; no service, persistent aggregate, dependency or framework
> decision changes. See the M2-07 section of the properties spec and rendering
> strategy. This ADR remains Proposed.

> M3-05 follow-up (2026-12-28): the same unit route requests a typed,
> paginated staff-only roster by calendar date. The roster bypasses the
> in-memory workspace cache and does not change the rendering, authorization
> authority, or persistence boundary. This ADR remains Proposed.

> M2-04 implementation note (2026-12-20): `/map/[id]` extends the existing
> dynamic workspace route pattern for a read-only unit destination. Client
> interactions and the scoped map API remain within the established frontend/API
> boundary. The route preserves validated sign-in return state; no rendering,
> caching, persistence, authentication-provider or deployment decision changes.
> This note does not change the ADR's approval status. Verification and scope:
> [M2-04](../testing/m2-04-interactive-floor-map.md).

> Shared-layout follow-up (2026-12-20): the properties client now edits a local
> placement draft and sends explicit versioned writes to the existing .NET API.
> SQL stores shared geometry in Units and the additive LayoutFeatures table;
> browser storage does not become an authority. Existing building authorization,
> application audit capture and geometry-cache invalidation are reused. The schema
> extension is documented in the model/dictionary; it introduces no new service,
> persistence technology or realtime channel and does not accept this proposed ADR.

- Status: Proposed
- Requirement: [FE-C01 (#80)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/80)

## Context

The web app needs a framework that supports server-rendered routes, interactive
client components, and a same-origin API boundary. Product rules, authorization,
and persistence belong in the .NET API. The frontend foundation also needs
reproducible checks that reviewers can run locally and in CI.

## Decision

Use Next.js 16+ App Router, React 19.2+, and strict TypeScript for the frontend.
CI must run explicit lint and formatter checks in addition to type-checking,
tests, and the production build. Use the supported Node.js version from the
frontend build and keep dependencies locked.

Keep React components that manage browser state or browser APIs behind client
boundaries. Route data access through the .NET API, including calls made by
Next.js server code. Do not persist access tokens in browser storage or cache
authenticated responses in a shared cache. Treat deployment configuration as
runtime input rather than baking environment-specific values into the image.

## Trade-offs

App Router gives us server and client components, nested layouts, and a
standalone Node deployment in one framework. It also introduces browser/server
boundaries, hydration, and caching behavior that must be checked explicitly.
TanStack Start also meets the track requirements, but Next.js gives us an
existing, tested App Router foundation to build on and avoids maintaining a
second framework setup.

This ADR does not prescribe a rendering strategy for every route, replace the
typed API client, or choose the Entra session design. Those decisions are
tracked in [FE-C02 (#88)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/88),
[FE-C04 (#90)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/90),
[SEC-02 (#131)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/131),
and [ARC-05 (#206)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/206).
See the [FE-C02 rendering strategy](../architecture/frontend-rendering-strategy.md)
for the proposed routes, component boundaries, and freshness rules.
See the [FE-C01 spec](../specs/fe-c01-frontend-foundation.md) for the adoption
plan and behavior-parity checks.

## SEC-05 implementation update (2026-12-15)

The same-origin frontend proxy forwards the browser's `Origin` header to the
API. For unsafe requests, the API checks a supplied origin against the existing
`Cors:Origins` allowlist and still requires antiforgery validation. Deployments
must configure the public frontend origin in that list. CORS preflight and
mutation tests cover configured and untrusted origins. This documents an
implementation control; it does not select a new frontend or identity
architecture, and this ADR remains Proposed.

## SEC-13 self-profile read

The resident profile widget reads the signed-in person's contact details
separately from session bootstrap. This response is `no-store` and bypasses
the app's in-memory workspace cache. The backend compares the widget's
expected account with the authenticated account; cross-tab notifications
invalidate the view but are not the authorization boundary. The existing
session boundary and dashboard rendering model stay in place. See the
[rendering strategy](../architecture/frontend-rendering-strategy.md)
and [privacy and retention design](../operations/privacy-and-retention.md).

## Frontend container runtime amendment (2026-12-22)

Replace the Debian/glibc frontend build/runtime combination with the explicitly
approved, digest-pinned Node 24.23.0 Alpine 3.25 base and musl-compatible native
dependencies. The delivered filesystem is assembled into `scratch` after
removing shells and package managers; retain UID/GID 65532, CA certificates,
the Node healthcheck path and writable Next cache. This removes the vulnerable
glibc dependency instead of accepting an unfixed High finding. Build and
runtime must stay on the same libc family, including offline package caches.
See the [runtime design and validation](../architecture/image-delivery.md#frontend-musl-runtime-2026-12-22)
and [pre-adoption approval](../dependency-vetting.md#frontend-musl-base-2026-12-22).

The trade-off is maintaining our small runtime-assembly step rather than using
Google's preassembled Distroless image, plus validating musl native modules.
No framework, rendering, service boundary, authorization or persistence
decision changes. This amendment does not accept this Proposed ADR.
