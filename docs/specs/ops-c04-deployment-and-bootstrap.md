# Feature spec: OPS-C04 deployment and bootstrap (retrospective)

- Requirements: [OPS-C04 (#119)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/119);
  published-image evidence also relates to [OPS-C05 (#120)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/120).
  Baseline and implementation: [feature-spec index](README.md).
- Runbook: [Rancher startup guide](../rancher-startup.md).

## Problem and scope

Developers need repeatable startup of the website, API, and SQL Server
without overwriting existing data or credentials. A tagged-image path
must start the same stack without rebuilding the app locally.

## Acceptance criteria and current evidence

- **Source startup:** The default Rancher launch builds from source and
  waits for readiness. An opt-in offline frontend build keeps the ordinary
  build path untouched. Preview includes local HTTPS and the existing
  persistent SQL volume.
- **Bootstrap:** The launchers support opt-in local administrator
  provisioning and synthetic seed after readiness. Repeated setup preserves
  existing credentials and data; Local provisioning is not a Production or
  Entra account-creation path.
- **Tagged startup:** [#283](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/283)
  adds a pull-only override for a matching web/API image pair. Compose
  configuration and launcher simulations were checked; a fresh-volume
  start from actual published tags was not. The separate cache service is
  still outstanding under OPS-C04.

## API and launch contract

No new application API routes. The app still uses `/health/live` and
`/health/ready` for process and SQL readiness. Source remains the default;
published-image mode uses `RELEASE_IMAGE_PREFIX` and `RELEASE_TAG` and
cannot be combined with offline frontend mode. See the [launch commands](../rancher-startup.md)
and [Compose override](../../docker-compose.release.yaml).

## Data changes

### DB-C04 update (2026-12-10)

Initialization now runs in a one-shot `migrate` service before the API, which
uses a separate limited SQL login and mounted password. Explicit `-Seed`
creates the full PX-08 fixture and four named role accounts, not the old
six-unit/no-login dataset. No domain schema changes are introduced.
See the [DB-C04 spec](db-c04-migrations-and-seed.md),
[runbook](../architecture/migrations-and-seed.md), and
[Proposed ADR 009](../adr/009-controlled-database-initialization.md).
This local implementation does not replace the historical published-image
evidence or complete OPS-C04's outstanding cache-service requirement.

The launchers keep SQL in the persistent named volume. Bootstrap and seed
are explicit options, not reset instructions. Apply the existing migrations
under controlled startup and supply credentials through private configuration;
this spec changes neither the schema nor stored data.

## Runtime security maintenance (2026-12-09)

For [OPS-C07 (#122)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/122),
the API keeps ASP.NET Core `10.0.16` on Ubuntu Noble chiseled-extra, with a
refreshed image digest. That digest still needs Ubuntu's fixed
`libc6=2.39-0ubuntu8.13`. The frontend keeps the same Node.js 24 / Debian 13
non-root distroless runtime and needs Debian's fixed
`libc6=2.41-12+deb13u6`. Until the upstream images include these fixes,
build-only stages extract each distribution's matching package over its
runtime, including the loader, libraries, copyright notices, package control
record, and checksums. The API's other package records are preserved; the
frontend's distroless per-package record is replaced with the actual updated
package record. No package manager, shell, or npm tooling is copied from
either build image.

The fixed package version is explicit: a missing version fails the build
rather than silently falling back. Replace this temporary package overlay
with refreshed upstream digests when those images contain the fixes. Existing
Compose HTTP/readiness/proxy checks and High/Critical image scans remain
the validation gates. This changes neither deployment topology, API behavior,
SQL schema, data-model relationships, nor the data dictionary; no ADR decision
or acceptance status changes.

### Backend package archive snapshot (2026-12-24)

The live Ubuntu archive no longer indexes the pinned `libc6=2.39-0ubuntu8.13`.
The backend build uses the official Ubuntu snapshot at `20261222T180000Z` for
both package-index update and download, retaining the same package and
authenticated APT verification. The build stage uses the pinned runtime
image's CA bundle for HTTPS and fails if an index update fails. Snapshot
availability is an external build dependency; review the pin and source as
upstream packages change. This is not a security upgrade or a scan exception:
image scans and all existing Compose and release gates still apply. The
snapshot changes neither the runtime topology nor the API, SQL model, or
dictionary.

## Frontend runtime security amendment (2026-12-22)

The December 9 frontend overlay above is historical. Debian's
`libc6=2.41-12+deb13u6` now has the unfixed High CVE-2026-146838.
The approved replacement uses Node 24.23.0 on Alpine 3.25/musl for both build
and runtime, pinned by digest. The final image contains only the cleaned
filesystem, not the SDK layers containing removed tools. Shells, APK and npm
tooling remain absent; CA certificates, UID/GID 65532, port 8090, startup,
healthcheck and writable Next cache remain required.

The offline helpers must cache musl variants, and normal production builds
and native image-processing checks must succeed. PR and publication pipelines
verify that contract with `scripts/Test-FrontendImage.ps1`; existing Compose,
browser, image-secret and vulnerability gates stay blocking. No scan exception
is introduced. The backend Ubuntu libc overlay is not changed. See the
[runtime architecture](../architecture/image-delivery.md#frontend-musl-runtime-2026-12-22)
for the exact digest and [ADR 006](../adr/006-nextjs-frontend.md#frontend-container-runtime-amendment-2026-12-22)
for the trade-off; its status remains Proposed. API behavior and SQL
model/dictionary/index definitions are unaffected by this runtime amendment.

## Local browser transport update (2026-12-09)

For [issue #315](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/315),
the default Compose website is available at `http://localhost:8090` and binds
to loopback only. The frontend-to-API connection remains HTTPS, the backend
still rejects non-HTTPS application requests, and session/antiforgery cookies
remain Secure, HttpOnly, and SameSite=Strict. Browsers treat the `localhost`
origin as a secure context; the local auth smoke script forwards Secure cookies
explicitly because its HTTP client does not apply the browser's localhost
exception. Frontend TLS remains configurable for Entra and interactive Swagger
testing. The prior HTTPS acceptance text records the historical baseline.
This changes no routes, API contracts, SQL schema, or stored data. The data
model and dictionary remain unaffected because this is a transport-only change.
No ADR status or acceptance claim is changed.

## TLS offload and HTTP backend update (2026-12-10)

This update supersedes the December 9 frontend-to-API HTTPS arrangement for
issue #315. In local Compose, the API listens on HTTP at `backend:8080`, with
`http://localhost:8080` available only through a loopback host binding. The
Next.js proxy reads `BACKEND_BASE_URL`, defaulting to `http://localhost:8080`
for host-run development; Compose sets it to `http://backend:8080`. The
backend uses a Kestrel HTTP listener in local Compose and App Service. See
the hosted transport update below for the supported TLS boundary. Secure,
HttpOnly, SameSite cookies and antiforgery validation remain enabled.

The public frontend listener also uses HTTP behind TLS offload. Production
startup still requires the explicit `ALLOW_INSECURE_HTTP=true` setting when
TLS is terminated upstream. No PaaS provider or deployment resource is selected
by this update. It changes no routes, API payloads, database schema, persisted
data, or data access patterns; the data model and dictionary remain accurate.
The related hosting ADR remains Proposed.

## Certificate-free local login (2026-12-11)

This supersedes the local TLS setup for [#315](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/315).
Use HTTP both from the browser to the loopback frontend and from the frontend
to `http://backend:8080`. Both launchers, PR CI and the tagged-image smoke use
this path. Controller requests still require a matching CSRF cookie and token.
Only opt-in Development with Local auth and an HTTP `localhost` public origin
uses the local HttpOnly, SameSite=Strict CSRF cookie without Secure. The
`__Host-` Secure session cookie is unchanged. Deployment does not enable this
local override.

On 2026-12-10, the API [base image](../../backend/Dockerfile) moved to
ASP.NET Core/.NET `10.0.16` on the same Ubuntu Noble chiseled-extra variant
to address High runtime findings. The upstream image still contains
`libc6=2.39-0ubuntu8.12`, so retain the existing `2.39-0ubuntu8.13` overlay.
The SDK, frontend image, and release gates are unchanged.

## Hosted TLS and retirement of proxy IP settings (2026-12-16)

For Entra hosting with TLS offload to Kestrel HTTP, this release supports
App Service HTTPS Only ingress. On separate App Services, point
`BACKEND_BASE_URL` at the backend's public HTTPS origin. Verify HTTPS Only
and that application traffic cannot reach the container directly, then opt
in with `Hosting__AppServiceHttpsOnly=true`. The backend does not trust
forwarding headers. The setting is off by default and is not used by local
Compose.

The former `Hosting:TrustedProxyAddresses` configuration is retired, and
startup rejects it rather than silently ignoring it. Entra hosts that
offload TLS to Kestrel HTTP outside App Service are no longer supported
by this release. Move that deployment to verified App Service HTTPS Only
ingress before upgrading, or stay on the previous image until migration.
Do not enable broad forwarded-header handling or the local HTTP auth
override as a substitute.

For [SEC-06 (#211)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/211),
enable the same sticky opt-in on the frontend after separately verifying its
HTTPS Only ingress. The frontend and HTTPS backend emit host-only, 30-day
HSTS; App Service, not the containers, enforces public HTTP-to-HTTPS
redirection. Local Compose remains HTTP without HSTS. Frontend HTML retains
its nonce-based CSP with `frame-ancestors 'none'`. Verify the exact serving
revision against the [transport and header checklist](../operations/app-service-delivery.md#sec-06-transport-and-header-checks).

For this cutover, deploy directly to each destination slot without swapping.
Follow the [slot cutover and rollback steps](../../frontend/README.md#frontend-https-and-cookie-sessions).
Before restoring traffic on the destination, verify HTTPS enforcement, the
Secure CSRF cookie, and a complete browser sign-in and write. No database
or authorization contract changes.

## Test cases

[LocalAuthTests](../../backend.Tests/LocalAuthTests.cs) cover repeated
admin provisioning and Entra-mode denial. [Rancher guard tests](../../scripts/Test-RancherGuard.ps1)
and #283's Compose/simulation evidence cover launch guardrails, not image
publication or live startup. Verify a real tag, migrations, readiness, and
the smoke flow against an isolated fresh volume for OPS-C05.
