# Building Operations frontend

The Next.js App Router hosts the workspace. The .NET API still owns
authorization, business rules, and persistence. See the [root README](../README.md)
for the Rancher Desktop deployment and application acceptance check.

## Local frontend development

Use Node.js 24.22.3 with npm 11.19.1, matching the pinned Docker build image.
Use the configured package-manager feed/proxy. The image defaults to the CFS
proxy; pass `NPM_REGISTRY` from your environment when another feed is configured.
An existing `.env` setting still overrides the default. The `ws`, `tldts`, and LRU cache
overrides pin feed-available versions published more than seven days ago because
the incoming lockfile referenced versions unavailable from CFS.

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
$env:BACKEND_URL = 'https://localhost:8080'
$env:NODE_EXTRA_CA_CERTS = '<absolute path to trusted local CA certificate>'
npm run dev -- --port 8090 --experimental-https
```

Open <https://localhost:8090>. The frontend forwards API calls to the specified
backend at runtime. Use the same hostname for the page and its sign-in flow.
Do not run bootstrap or seed against an existing initialized database.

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
`npm run test:server` tests the HTTPS front door and legacy hosting compatibility;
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

Use native constraints for required values, lengths, ranges, and number
precision. Mirror payload-only rules that need multiple fields or whitespace
checks in the `validate` callback, as in repair reporting and billing preview.
The generated OpenAPI types check request shapes, not validation at runtime.
Leave authorization, concurrency, and database-dependent rules to the API.
These changes do not alter the data model or API contracts.

## Update the generated API client

After an API contract change, run `pwsh -File scripts/Update-OpenApi.ps1`
from the repository root, then `npm run api:generate` from `frontend`.
Check in the updated OpenAPI document and generated types together.
`npm run api:check` verifies that the generated types match the document.
The workspace client derives paths, methods, request bodies, and documented
JSON responses from these types. For endpoints that do not yet declare a
response schema, it uses explicit response models until the server contract
includes them. Generation does not change cookie or CSRF handling.

## Production HTTPS and cookie sessions

The standalone image runs `server.cjs`, which terminates TLS on port 8090 and
streams requests to the generated Next.js standalone server bound only to
loopback. Set `TLS_CERT_FILE` and `TLS_KEY_FILE` to mounted PEM files readable by
UID 65532, `BACKEND_URL=https://backend:8443`, and
`NODE_EXTRA_CA_CERTS=/certs/localhost.pem` to trust the backend and local frontend
certificate. Certificate SANs must cover `localhost` and `backend` as appropriate.
Compose publishes frontend port 8090 as `https://localhost:8090`.
Do not expose the internal Next.js port (3000).
Compose can check readiness with `/nodejs/bin/node server.cjs --health-check`;
this calls `https://localhost:8090/health/ready` with certificate verification.

Public `/config.json` returns exactly `{ "mode": "Local" }` or
`{ "mode": "Entra" }`. Microsoft sign-in is a backend redirect; no MSAL,
browser access tokens, client secret, or application-registration configuration
belongs in the frontend. Requests use Secure/HttpOnly cookies and CSRF headers.
The backend owns authorization and the repair reopening deadline; the UI
consumes `canReopen` and `reopenUntil` rather than calculating seven days locally.

CI/offline builders must install this lockfile and copy `server.cjs` and
`runtime-config.cjs` beside standalone `server.js`, along with `.next/static`
and `public`. The Dockerfile does this automatically. Regenerate any offline npm
cache after these dependency changes.
