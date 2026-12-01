# Building Operations frontend

The Next.js App Router hosts the workspace. The .NET API still owns
authorization, business rules, and persistence. See the [root README](../README.md)
for the Rancher Desktop deployment and application acceptance check.

## Local frontend development

Use Node.js 24.22.3 with npm 11.19.1, matching the pinned Docker build image.
The image build defaults to the public npm registry. Set `NPM_REGISTRY` for
Compose if your environment requires a registry that mirrors the locked packages.
An existing `.env` setting still overrides the default.

### Run the Compose stack when Docker cannot reach npm

From the repository root in WSL or Linux, with Node.js, npm, and Docker Compose
available and the usual Compose `.env` configured:

```bash
bash scripts/build-frontend-offline.sh --up
```

The helper layers the offline frontend override onto `docker-compose.yaml`.
It starts the frontend, API, and SQL in the foreground using the same ports,
health checks, and volumes as normal Compose. Only the frontend npm install
runs offline: the helper downloads the locked packages on the host into a
temporary cache, and the image build checks their lockfile integrity.

The host needs access to a complete, approved npm registry. Set `NPM_REGISTRY`
in the shell if needed; the default is public npm. The API build and image pulls
still need their normal network access. Follow the [root README](../README.md)
for first-time database bootstrap and seeding; `--up` does not run those steps.
To build only the frontend image without starting anything, omit `--up`.
CI and production continue to use the normal build.

### Run the frontend without rebuilding the image

With the API and SQL running and a local administrator already provisioned:

```powershell
Set-Location frontend
npm ci --no-audit
$env:AUTH_MODE = 'Local'
$env:BACKEND_URL = 'http://127.0.0.1:8080'
npm run dev
```

Open <http://localhost:3000>. The frontend forwards API calls to the specified
backend at runtime. Use the same hostname for the page and its sign-in flow.
Do not run bootstrap or seed against an existing initialized database.

When changing dependencies, regenerate `package-lock.json` with the builder's
npm version and verify with `npm ci` in a clean checkout. Older npm versions
can omit entries for optional WASM dependencies even when installation succeeds.

Run `npm run lint`, `npm run format:check`, `npm run typecheck`, `npm test`,
and `npm run build` before reviewing a production change. CI lints the entire
frontend. The formatting check covers the App Router, proxy, and frontend
configuration; formatting the inherited workspace is a separate change.
Use `npm exec -- prettier --write <file>` to format a covered file.
`npm run test:server` still tests the legacy host; the
Next.js forwarding checks run under Vitest. The Entra browser flow needs
separate verification before cutover; see [SEC-02 / ARC-05 (#131)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/131).
