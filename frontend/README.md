# Building Operations frontend

The Next.js App Router hosts the workspace. The .NET API still owns
authorization, business rules, and persistence. See the [root README](../README.md)
for the Rancher Desktop deployment and application acceptance check.

## Local frontend development

Use Node.js 24.23.0 with its bundled npm for local development, matching the
pinned Docker build and runtime image. CI also validates Node.js 24.22.3;
the offline cache helpers independently pin npm 11.19.1. These separate
validation/cache-tool pins do not define the container version.

Use the configured package-manager feed/proxy. The image defaults to the CFS
proxy; pass `NPM_REGISTRY` from your environment when another feed is configured.
An existing `.env` setting still overrides the default. The `tldts` and LRU cache
overrides retain feed-available versions selected because the incoming lockfile
referenced unavailable versions. The `ws` **8.23.4** and `js-yaml` **4.3.3**
overrides instead pin explicitly authorized security patches for existing
transitive dependencies; no new direct dependency is added. Their purpose and
exact-version license evidence are in the
[dependency-vetting record](../docs/dependency-vetting.md#px-03-existing-npm-security-overrides-2027-01-01).
The original seven-day feed-selection rationale does not describe these security
overrides. Node/npm and Docker/CI/offline-helper pins remain unchanged.

### Run the Compose stack when Docker cannot reach npm

See the [Rancher startup guide](../docs/rancher-startup.md#offline-frontend-helpers)
for the offline launchers and standalone frontend build helpers. Only npm
installation inside the Docker build is offline; CI and production continue
to use the normal build.

### Run the frontend without rebuilding the image

With the Compose API and SQL running and a local administrator already
provisioned, stop the Compose frontend before running Next.js directly:

```powershell
Set-Location frontend
npm ci --no-audit
$env:AUTH_MODE = 'Local'
$env:BACKEND_BASE_URL = 'http://localhost:8080'
npm run dev -- --port 8090
```

Open <http://localhost:8090>. The frontend forwards API calls to the specified
HTTP backend at runtime. `BACKEND_BASE_URL` defaults to
`http://localhost:8080` when unset. Use `localhost` (not `127.0.0.1`) so the
browser can send Secure session cookies on the loopback HTTP origin. Do not run
bootstrap or seed against an existing initialized database.

When changing dependencies, regenerate `package-lock.json` with the builder's
npm version and verify with `npm ci` in a clean checkout. Older npm versions
can omit entries for optional WASM dependencies even when installation succeeds.

Run `npm run lint`, `npm run format:check`, `npm run typecheck`, `npm test`,
`npm run test:server`, and `npm run build` before reviewing a production change. CI lints the entire
frontend. The formatting check covers the App Router, proxy, and frontend
configuration; formatting the inherited workspace is a separate change.
Use `npm exec -- prettier --write <file>` to format a covered file.
CI audits the complete npm lockfile with pinned Trivy, including development
dependencies, instead of calling the rate-limited CFS npm audit API. Package
downloads still use the configured feed. High and critical findings remain
blocking, including unfixed vulnerabilities, except for the engineer-approved
72-hour exception in `.github/trivyignore-npm.yaml`: only CVE-2026-137199 in
`cross-spawn@7.0.6` in this lockfile, expiring at **2026-12-06 21:48:12 UTC**.
The finding remains visible in CI output and blocks again after expiry.
This accepts the known risk; it does not fix the dependency. Upgrade to patched
`7.1.2` and remove the exception when the configured feed makes it available.
No other findings, package versions, or production-image scans are exempted.
Scanner or vulnerability-database failures also fail the check.
`npm run test:server` tests the HTTP/HTTPS front door and legacy hosting compatibility;
the Next.js forwarding checks run under Vitest. The live Entra browser flow
needs separate verification before cutover; see [SEC-02 (#131)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/131)
and [ARC-05 (#206)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/206).

## Forms and validation

Use the shared `ActionForm` and `Field` for API-backed forms. The client React
Action sends requests through the existing typed cookie/CSRF client. Pending
submissions disable the fieldset; failed submissions preserve input values.
Match field names to the API DTO, or set `Field`'s `errorKey` for an alias
such as `unitId`. MVC `ProblemDetails.errors` render alongside their controls;
the first invalid control in form order receives focus, and errors without a
matching control remain visible in the form alert.

Declare required values, lengths, patterns, date/number bounds and number
precision with native attributes. Before disabling pending controls, `ActionForm`
checks them and renders messages generated from the API's
`x-validation-messages` policy. `noValidate` prevents competing browser bubbles;
it does not disable this shared validation. Email and phone checks follow the
existing .NET annotations rather than stricter HTML email/telephone formats.
Keep cross-field rules in `validate`, as in billing preview. Standard control
errors take precedence over a callback's message for the same field.

Use complete DTO paths in `errorKey`, including `terms.currency` and
`expenses[1].name`. Matching ignores case and a JSON `$` root, preserves array
indexes, and recognizes a single `request`, `body`, `input` or `model` prefix.
It never falls back to the last segment of an unknown nested path.
Editing clears obsolete feedback; failed submissions retain values and files.
The API still enforces validation, authorization, concurrency and domain rules
even when a caller bypasses the browser. The generated OpenAPI types check
shapes, not runtime validity. See [PX-03](../docs/specs/px-03-consistent-validation.md)
for the intentional request-error prose change and verification scope.

## Update the generated API client

After an API contract change, run `pwsh -File scripts/Update-OpenApi.ps1`
from the repository root, then `npm run api:generate` from `frontend`.
Check in the updated OpenAPI document, generated types and generated validation
messages together. `generate-api.mjs` uses the existing installed
`openapi-typescript` executable and emits the public message dictionary without
an additional dependency. `npm run api:check` checks both outputs against the
document and fails if the policy is missing, invalid or stale.
The workspace client derives paths, methods, request bodies, and documented
JSON responses from these types. For endpoints that do not yet declare a
response schema, it uses explicit response models until the server contract
includes them. Generation does not change cookie or CSRF handling.

## Frontend HTTPS and cookie sessions

The standalone image runs `server.cjs` as the public frontend listener and
streams requests to the generated Next.js standalone server bound only to
loopback. The local Compose stack serves the frontend over HTTP at
`http://localhost:8090` and the API over HTTP on loopback at
`http://localhost:8080`. The frontend container calls the backend service at
`http://backend:8080`; host-run frontend development defaults to
`http://localhost:8080`. Set `BACKEND_BASE_URL` to the reachable API origin in
deployed environments. On App Service, TLS termination protects the public
connection; the application containers listen on HTTP behind that boundary.
Local Compose runs Local authentication without certificate setup. Use
`localhost` for the browser so it accepts the Secure session cookie on loopback.
Local Development uses a separate HttpOnly, SameSite=Strict CSRF cookie and
still requires the CSRF token for writes. Deployed cookies retain their Secure
policy; do not enable `Auth__AllowLocalHttp` there.

For separate App Services, enable **HTTPS Only** on both apps. The frontend
uses `BACKEND_BASE_URL` for the backend App Service's public `https://`
origin. Set `ALLOW_INSECURE_HTTP=true` on the frontend so it listens over
HTTP behind the TLS-terminating edge. After verifying HTTPS Only and that
the frontend container is not directly reachable, set the sticky frontend
setting `Hosting__AppServiceHttpsOnly=true`. This opts the public frontend
origin into HSTS (`max-age=2592000`, exact host only, no preload), not HTTP
redirection. The frontend requires App Service, Entra mode and an HTTPS
`BACKEND_BASE_URL` for this setting; it does not rely on forwarded headers
to decide when to send HSTS. Leave it unset for local Compose.

On the backend, set `Auth__PublicOrigin` to the frontend's public HTTPS
origin and leave `Auth__AllowLocalHttp` unset. Once **HTTPS Only** is
verified on the backend app or slot, set the sticky setting
`Hosting__AppServiceHttpsOnly=true`. Use it only when the container receives
application traffic exclusively through App Service HTTPS ingress. The API
requires an App Service instance and Entra mode for this opt-in and does not
trust forwarded headers. It cannot verify the control-plane HTTPS Only
setting itself. Do not publish the container port directly or disable
HTTPS Only while this setting is active.

**Do not use a slot swap, swap with preview, or auto swap for this cutover.**
A separate slot is for verification only. During
[swap warm-up](https://learn.microsoft.com/azure/app-service/deploy-staging-slots#what-happens-during-a-swap),
App Service applies the destination's sticky settings to the source before
routing traffic; testing with the source slot's settings does not verify
that configuration.

Deploy directly to each destination slot, including production, during a
maintenance window. Keep user traffic off the slot while switching the image
and settings. On that destination, set sticky
`Hosting__AppServiceHttpsOnly=true` and remove `Hosting__TrustedProxyAddresses`
and all indexed entries before starting the new backend image; it refuses to
start with legacy settings. If rolling back, keep user traffic off the slot
until the previous image and its matching configuration are restored.

Before restoring user traffic, verify on the destination that HTTP redirects to HTTPS,
HTTPS `/api/v1/auth/csrf` returns `200` with a Secure antiforgery cookie, and
a fresh Entra sign-in and authenticated write succeed through the frontend.
Verify the [SEC-06 transport and header checks](../docs/operations/app-service-delivery.md#sec-06-transport-and-header-checks)
on the serving image pair.
Do not enable `ASPNETCORE_FORWARDEDHEADERS_ENABLED`. Local Compose does not
use this hosting opt-in. See [OPS-C04](../docs/specs/ops-c04-deployment-and-bootstrap.md#hosted-tls-and-retirement-of-proxy-ip-settings-2026-12-16)
for migration from other hosts.

Do not expose the internal Next.js port (3000).
Compose checks local HTTP readiness with `/nodejs/bin/node server.cjs --health-check`.

Public `/config.json` returns exactly `{ "mode": "Local" }` or
`{ "mode": "Entra" }`. Microsoft sign-in is a backend redirect; no MSAL,
browser access tokens, client secret, or application-registration configuration
belongs in the frontend. Requests use Secure/HttpOnly cookies and CSRF headers.
The backend owns authorization and the repair reopening deadline; the UI
consumes `canReopen` and `reopenUntil` rather than calculating seven days locally.

Frontend-generated failures, including backend/Next.js unavailability and invalid
public configuration, return safe ProblemDetails with matching `traceId` and
`X-Correlation-ID`, `no-store`, and no body for HEAD. Failure diagnostics use
fixed classifications and allow-listed network codes, never raw exception objects
or messages. Upstream API errors and correlation pass through unchanged. A stream
that fails after headers are sent is terminated, not rewritten. See the
[SEC-11 error contract](../docs/architecture/api-conventions.md#authentication-and-frontend-boundaries-sec-11-2026-12-14).
This changes error payloads only; rendering, cookies, CSRF, authorization and data
access remain unchanged.

CI/offline builders must install this lockfile and copy `server.cjs`,
`runtime-config.cjs` and `http-errors.cjs` beside standalone `server.js`, along with `.next/static`
and `public`. The Dockerfile does this automatically. Regenerate any offline npm
cache after these dependency changes.

### Container runtime and native packages

The Docker builder and shellless runtime use the same pinned Node 24.23.0
Alpine 3.25/musl base. Both offline helpers select Linux **musl**, not glibc;
regenerate caches created before this change. Do not add a glibc compatibility
package to work around missing native modules.

Verify a built image without replacing a running app:

```powershell
.\scripts\Test-FrontendImage.ps1 -Image <built-frontend-image>
```

Run that command from the repository root. It uses a disposable, network-isolated
container to check non-root execution, CA certificates, cache writes, shell/npm
absence and native Sharp processing. Existing Compose HTTP/health/browser checks
and image scans are still required. See the
[runtime architecture](../docs/architecture/image-delivery.md#frontend-musl-runtime-2026-12-22).
