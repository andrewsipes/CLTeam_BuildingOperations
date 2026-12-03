# Building Operations - CLTeam Dev Academy

[Features](#current-features) | [Deployment](#start-locally) |
[Testing](#tests) | [API](#api-guide) |
[Requirements and remaining work](#requirements-traceability-and-unresolved-pdf-requirements)

## Application

The backend is an ASP.NET Core **.NET 10** controller API, organized as a modular
monolith. It uses **SQL Server**, Entity Framework Core migrations, and
development-only local password sign-in or **Microsoft Entra ID delegated access
tokens**. The Next.js web app calls the API and does not connect directly to
SQL Server. The web app includes both sign-in modes,
role-scoped navigation, dashboards, data-driven property maps, resident move-in
and lease history, maintenance workflows and attachments, utility readings,
billing previews and simulated payments, announcements, notifications, audit
export, and administration.

The local deployment has three containers:

```text
Browser: http://localhost:8090
    -> Next.js web app + same-origin API
    -> ASP.NET Core API
    -> SQL Server (persistent named volume, no published database port)
```

### Current features

These features are implemented in the web app or its backend API;
the authorization and setup boundaries below still apply.

| Feature | Current capability |
|---|---|
| Sign-in and permissions | Local administrator password sign-in for development; optional Entra sign-in; Administrator, BuildingManager, Resident, and Technician roles enforced by the API. |
| Properties and maps | Buildings, floors, units, stored map geometry, and occupancy/open-maintenance indicators. |
| Residents and leases | People, households, membership, ownership, move-in, leases, and occupancy history; overlapping leases are rejected. |
| Maintenance | Submit, triage, assign, start, resolve, close, cancel, and eligible reopen operations; priority-based deadlines, history, resident-visible comments, private staff notes, and private PNG/JPEG attachments up to 2 MiB. Assignment requires a building-authorized technician. |
| Utilities | Meters, dated readings, and effective-dated tariffs; validation for missing, decreasing, duplicate, or incompatible readings. |
| Billing | Rent proration, utility charges, shared costs allocated equally or by floor area, read-only previews, and immutable issued statements. Payments are simulated, retry-safe, and cannot exceed the outstanding balance. |
| Announcements and notifications | Targeted and scheduled announcements, automatic publication/expiry, in-app notifications, and read tracking. No email or Teams delivery. |
| Dashboards and reporting | Role/building-scoped summaries, append-only audit history, and authorized maintenance CSV export. |
| Administration and automation | People/account/role administration, configurable priority-based SLA hours, lease-expiry reminders, overdue checks, and eligible repair auto-closure. |
| Operations | SQL migrations and persistent storage, transactional updates, concurrency checks, bounded caching, health endpoints, structured logs, and correlation IDs. |

**Available immediately in local mode:** the initial administrator can inspect
the seeded properties and use administrator-authorized features. `-Seed` creates
two buildings, each with three leased residential units and synthetic residents.
It does not create technician, manager, or resident login accounts.

**Requires additional setup:** local mode supports only the initial local
administrator login. Additional accounts in **People & access** are Entra-linked
accounts, not additional local username/password accounts. Separate role-based
sign-ins require Entra configuration, account provisioning, and building-scoped
roles; residents also need household membership and an active lease.

**Not claimed complete:** real payments, external messaging, public-production
hardening, full browser/multi-role acceptance, and the original PDF's unverified
requirements. See the requirements section for the remaining decisions.

### Start locally

Run the quick start from **PowerShell 7 on the Windows host**.

Prerequisites: a checkout containing this implementation,
**Rancher Desktop** with the **dockerd (moby)** container engine, and available
loopback ports **8090** (website) and **8080** (API). Run the commands below from
the repository root. Do not use Docker Desktop for this project.
Normal container builds do not need a local Node.js or .NET SDK installation;
the build containers provide both. Builds need access to the configured package
feeds and container registries. See the [Rancher startup guide](docs/rancher-startup.md)
for help choosing a script, offline frontend builds, and Bash equivalents.

In Rancher Desktop, open **Preferences > Container Engine > General** and select
**dockerd (moby)**. This engine provides the Docker API used by the existing
`docker` and `docker compose` commands; those commands do not require Docker
Desktop. The containerd/nerdctl engine is not supported by the current test
runner. See the [Rancher Desktop container-engine documentation](https://docs.rancherdesktop.io/ui/preferences/container-engine/general/).

Start Rancher Desktop, then open a fresh PowerShell window and check:

```powershell
docker context ls
docker info
docker compose version
```

Verify that the CLI is connected to Rancher Desktop, not Docker Desktop, before
starting the application or tests. If it still points at Docker Desktop, correct
the selected endpoint first. The scripts do not switch your container context.

On Windows, Rancher can use the `default` context rather than a context named
`rancher-desktop`. Quit Docker Desktop before starting Rancher; the two desktop
runtimes must not run together ([Rancher FAQ](https://docs.rancherdesktop.io/faq/)).
Changing a context does not start an engine. If the `docker_engine` named pipe is
missing, start Rancher Desktop and wait for its engine to become ready:

```powershell
Start-Process 'C:\Program Files\Rancher Desktop\Rancher Desktop.exe'
$env:DOCKER_CONTEXT = 'default'
docker info --format '{{.OperatingSystem}} | {{.Name}}'
```

The environment override applies only to that PowerShell session. Continue only
when the output identifies Rancher Desktop, for example
`Rancher Desktop WSL Distribution (containerized)`.

#### First deployment

1. Copy the configuration template only if `.env` does not already exist:

   ```powershell
   if (-not (Test-Path -LiteralPath .env)) {
       Copy-Item -LiteralPath .env.example -Destination .env
   }
   ```

   Open `.env` in your editor. Keep it private and untracked.
2. Leave `AUTH_MODE=Local` and `ASPNETCORE_ENVIRONMENT=Development`. Set
   `LOCAL_ADMIN_USERNAME=admin`, a `LOCAL_ADMIN_PASSWORD` of 12-128 characters,
   and a separate strong `MSSQL_SA_PASSWORD`. No Entra registrations or identity
   IDs are needed for this mode.
3. For the **first** deployment, run:

   ```powershell
   .\scripts\Deploy-Rancher.ps1 -Bootstrap -Seed
   ```

   The script checks the selected engine is Rancher Desktop, builds all three
   services, waits for SQL/API/website health, applies migrations, bootstraps
   the administrator, and adds synthetic properties. It does not install a
   container runtime or switch your Docker context. Bootstrap is an explicit,
   one-time operation. It refuses to run when an
   administrator already exists. There are no default passwords, fake production
   tokens, or header-based production authentication shortcuts.

4. Open **`http://localhost:8090`** and sign in as **admin** with the password
   you configured. The synthetic seed contains two buildings with three leased
   residential units each. Inspect **Properties**, **Residents & leases**,
   **Maintenance**, **Billing**, and **Audit & export**.

Local mode provisions the initial administrator only; the additional-account
editor links Entra identities, not additional local passwords. Use the Entra
configuration below when testing separate manager, resident, and technician
sign-ins. A resident also needs household membership and a current lease.

Local passwords are stored as salted, iterated password hashes in SQL. Sessions
use HttpOnly, SameSite=Strict cookies; mutations also require the CSRF token from
`GET /api/v1/auth/csrf` in the `X-CSRF-TOKEN` header. The website handles this
automatically. Five incorrect passwords lock an account for five minutes.
Local mode is rejected in Production. Recreating the backend container may
require signing in again; it does not delete database data or the password hash.
Changing `.env` after bootstrap does not reset an existing administrator
password. Changing the SQL password setting also does not automatically change
the password inside an initialized database.

#### Update, restart, or stop an existing deployment

If the database already has an administrator, **do not use `-Bootstrap` again**.
To rebuild and deploy source/configuration changes, or restart a stopped stack:

```powershell
.\scripts\Deploy-Rancher.ps1
```

For `Development` with `AUTH_MODE=Local`, use this repeatable command to
initialize a missing local administrator without resetting an existing one:

```powershell
.\scripts\Deploy-Rancher.ps1 -EnsureLocalAdmin
```

Do not combine `-EnsureLocalAdmin` with `-Bootstrap`. For Bash equivalents,
the combined offline deployment command, and standalone build helpers, see the
[Rancher startup guide](docs/rancher-startup.md).

`-Seed` is optional, Development-only, repeatable, and creates no Entra users.
The deployment uses the Compose project name `clteam-building-operations`.
Keep Rancher Desktop running while using the application. To inspect, stop, or
start the existing containers without deleting data:

```powershell
docker compose --project-name clteam-building-operations ps
docker compose --project-name clteam-building-operations logs --tail 100
docker compose --project-name clteam-building-operations stop
docker compose --project-name clteam-building-operations start
```

`start` reuses existing containers; it does not rebuild code, apply changed
container configuration, or create missing containers. Use `Deploy-Rancher.ps1`
for those changes.

Do not delete the `operations-sql` volume unless intentionally discarding the
database. Public website configuration contains no passwords; local administrator
and SQL passwords stay in ignored local/server configuration.

Check `http://localhost:8090/health/ready` for end-to-end web/API/database
connectivity. API routes start at `/api/v1` on that same origin.
The API is also available on loopback port 8080 for direct API testing.
In Entra mode use `Authorization: Bearer <access-token>` for API calls; local
mode uses the sign-in cookie. This also applies to `GET /openapi/v1.json`.
The generated [OpenAPI v1 contract](docs/openapi/v1.json) is versioned with the
source and documents both authentication modes.

#### Interactive API documentation

With the local Compose app running in `Development` and `AUTH_MODE=Local`,
sign in at **http://localhost:8090**, then open
**http://localhost:8080/swagger** in the same browser. Use `localhost` for both
URLs so the browser sends the existing local session cookie. Swagger UI and its
OpenAPI document both require that session; no separate sign-in is needed. For
local write requests, fetch a fresh token from `GET /api/v1/auth/csrf` after
signing in and enter it under `LocalCsrf` in **Authorize**. The browser sends the
cookies; do not paste a session cookie into the UI.

Swagger UI is served only in the ASP.NET Core `Development` runtime environment,
even when the container was built with `-c Release`. It is not served in
`Production`, `Release`, or other runtime environments. In Entra mode, use a
bearer-capable API client to retrieve `/openapi/v1.json`; opening Swagger in a
browser tab does not provide an Entra token.

#### Regenerate the API contract

After changing API metadata or payloads, regenerate the contract from the
repository root with PowerShell 7 and the .NET 10 SDK:

```powershell
./scripts/Update-OpenApi.ps1
```

Export does not need SQL Server or Entra credentials. Include the generated
JSON in the same change; the backend tests check it against the current generator.

#### Verify a deployment

```powershell
Invoke-WebRequest http://localhost:8090/health/ready
.\scripts\Test-LocalApplication.ps1
```

The health endpoint must return HTTP 200. In local mode, the second command
prompts for the administrator credentials and checks actual sign-in, protected
property/map/dashboard reads, OpenAPI, CSRF enforcement, and logout. Then open
**http://localhost:8090** in a browser to exercise the screens. The HTTP check
does not replace browser acceptance testing.

#### Common startup issues

| Symptom | Check or action |
|---|---|
| Docker Desktop is rejected | Quit Docker Desktop, start Rancher Desktop in dockerd (moby) mode, and verify `docker info`. On Windows use the session-scoped `DOCKER_CONTEXT=default` setting shown above when appropriate. |
| `docker_engine` pipe is missing | Rancher's engine is not available at that endpoint yet. Start Rancher, wait for readiness, and repeat the engine check before deployment. |
| Compose reports a missing password | Fill the required settings in `.env`; do not overwrite an existing deployment's credentials with a fresh template. |
| Administrator already exists | Rerun deployment without `-Bootstrap`. This refusal prevents replacing an initialized administrator. |
| Application is not healthy | Inspect the project-scoped `ps` and `logs --tail 100` output above. Confirm SQL is healthy, credentials match the existing database, and ports 8080/8090 are available. |
| Login is temporarily locked | Wait five minutes after five failed passwords, then retry with the configured account. |

#### Optional Entra sign-in

For Entra instead, set `AUTH_MODE=Entra` and configure these settings:

| `.env` setting | Value to copy from Entra |
|---|---|
| `ENTRA_TENANT_ID` | Directory (tenant) ID |
| `ENTRA_API_CLIENT_ID` | Backend app's Application (client) ID |
| `ENTRA_SPA_CLIENT_ID` | React app's Application (client) ID |
| `BOOTSTRAP_ADMIN_OBJECT_ID` | Initial administrator user's Object ID |

The API registration must issue v2 access tokens and expose delegated scope
`access_as_user`. The separate SPA registration uses authorization-code flow
with PKCE, redirects to **`http://localhost:8090`**, and has permission to
`api://<API-client-ID>/access_as_user`. Both registrations use the same tenant;
grant consent as required. Never put a client secret in React. The API validates
signature, issuer, tenant, audience, expiry, user object ID, and delegated scope.
An API access token is required, not an ID token or Microsoft Graph token.

Bootstrap does not overwrite existing administrators. If switching an already
initialized local database to Entra mode, use the authorized accounts editor
first to provision the intended Entra administrator and its Administrator role,
then redeploy without `-Bootstrap`.

#### Production status

This Compose deployment is for **local development/demo**, not a hardened public
internet deployment. For production, use Entra authentication, terminate HTTPS appropriately, configure trusted proxy handling
for the actual hosting environment, use a least-privilege runtime database login
separate from the migration owner, supply configuration from a secret store,
restrict `Cors:Origins` and `AllowedHosts`, and persist ASP.NET configuration
outside the image. Compose uses SA and a trusted self-signed SQL certificate
**only for local development**. Do not expose the database port.

### API guide

| Area | Routes and behavior |
|---|---|
| Identity | `GET /me`; administrator-only `/people`, `/accounts`, `/accounts/{id}/roles`; local-only `/auth/csrf`, `/auth/session`, `/auth/login`, `/auth/logout` |
| Properties | `/buildings`, `/buildings/{id}`, `/buildings/{id}/floors`, `/buildings/{id}/units`, `/buildings/{id}/map` |
| Occupancy | `/buildings/{id}/residents` (scoped directory and atomic move-in), `/households`, `/households/{id}/members`, `/units/{id}/owners`, `/units/{id}/leases`, `/leases/{id}/occupancy`, `/units/{id}/occupancy` |
| Maintenance | `/work-orders`, `/{id}`, `/{id}/transitions`, `/{id}/assignment`, `/{id}/priority`, `/{id}/comments`, `/{id}/internal-notes`, `/{id}/attachments` |
| Utilities | `/meters`, `/meters/{id}/readings`, `/tariffs` |
| Billing | `POST /billing-runs/preview`, `POST /billing-runs`, `/statements`, `/statements/{id}`, `POST /statements/{id}/simulated-payments` |
| Communications | `/announcements`; paginated `/notifications`; `/notifications/unread-count`; `POST /notifications/{id}/read`, `POST /notifications/{id}/unread`, and `POST /notifications/read-all` |
| Reporting | `/dashboard`, `/audit`, `/buildings/{id}/work-orders.csv` |
| Settings | `/settings/sla`, `/settings/sla/{priority}` |

All paths above are relative to `/api/v1`. Consult OpenAPI for HTTP verbs and
request schemas. Lists use `page` (default 1) and `pageSize` (default 25, maximum
100). Work orders support `buildingId`, `status`, `search`, and `sort=newest|due`;
properties support `search`. Unsupported sort values and invalid pagination
return ProblemDetails.

Notification history and unread counts are scoped to the signed-in account.
`POST /notifications/read-all` marks only that account's unread notifications
as read. Meter-reading events notify other building managers and administrators.

Malformed JSON and invalid query values return `400` validation ProblemDetails
with field errors, without echoing rejected values or parser details. A
well-formed request can still return `422`, for example a future-dated meter
reading (`future_reading`) or an end date at or before the start for membership,
ownership, lease creation, move-in, or occupancy (`invalid_dates`, `invalid_lease`,
or `invalid_occupancy`). A conflict with stored data, such as a decreasing reading
(`non_monotonic_reading`), an overlapping lease (`lease_overlap`), leasing common
space (`invalid_lease`), or recording occupancy against a cancelled lease or
outside its period (`invalid_occupancy`), returns `409`. Error responses use
`X-Correlation-ID` for support; when the client accepts ProblemDetails, its
`traceId` matches that header. Stack traces and raw database exceptions are not
part of the API response.

An administrator has global access. Building managers operate only in assigned
buildings. Technicians see only work assigned to them in an authorized building.
Residents report issues for current leased units or their building's common
spaces and see their own requests. Resident financial history follows the
household during the billed period, not the next tenant of the unit.
An Entra token by itself grants no application role.

The proposed maintenance lifecycle is:

```text
Submitted -> Triaged -> Assigned -> InProgress -> Resolved -> Closed
                 \          \
                  +----------+-> Cancelled
```

Submission can also be cancelled. Managers triage and assign; an assigned
technician starts and resolves work. A resident may close their own resolved
request. Managers may reopen a resolved request. Closed/cancelled work is terminal.
Assignment requires a building-authorized technician. Transition, assignment,
and priority requests must include the last returned base64 `version`; stale
versions return 409. Staff notes have distinct endpoints and are never included
in the resident-facing detail response.

### Correctness and operational behavior

- Dates use half-open periods `[from, until)`. Adjacent leases are allowed;
  overlapping leases are rejected under a per-unit SQL update/range lock.
- Billing uses decimal arithmetic and two-decimal, away-from-zero monetary
  rounding. Shared charges use largest-remainder allocation with stable GUID
  tie-breaking so allocated cents sum exactly.
- Rent is prorated by actual calendar days in each month. Billing periods are
  bounded to 366 days. Every residential unit must have one lease covering the
  entire requested period; missing/partial occupancy is rejected, not guessed.
- Meter readings are nonnegative, monotonic, unique by meter/date, and require
  exact billing-boundary values. Missing readings, missing tariffs, and mid-period
  tariff changes block issuance. Shared meters allocate consumption costs by the
  requested equal/floor-area rule. After issuance, backdated readings/tariffs that
  could alter that period are rejected.
- Preview is read-only. Issuance locks the building and atomically saves the run,
  statement lines, audit, and outbox. The building+period is the issuance
  idempotency key; replay with different inputs returns 409. Issued overlapping
  periods are rejected. The website submits the reviewed preview fingerprints;
  issuance rejects changed calculations with 409 `billing_preview_changed`.
  API clients can opt into this check using `expectedFingerprints`.
- Simulated payments require a nonempty GUID `idempotencyKey`. The same actor/key
  with identical inputs returns the original payment; changed inputs return 409.
  Concurrent payments serialize and cannot overpay a statement. No bank or card
  integration exists.
- SQL triggers and application guards make audit, workflow history, readings,
  tariffs, issued billing runs/lines, and payments append-only. Statement financial
  content is immutable; only its overdue flag can change. A database owner can
  bypass database controls; use a restricted runtime principal.
- A 30-second background worker uses a transaction-owned SQL application lock.
  SLA notifications, lease-expiry reminders, auto-close, overdue statements, and
  announcement publication/expiry are retry-safe. Outbox delivery creates
  **in-app** notifications atomically; it does not send email or Teams messages.
  Failures roll back, emit a sanitized error, and retry next tick.
- Map geometry and role-scoped dashboard aggregates are cached for at most 30
  seconds. Successful mutations and job runs explicitly invalidate the local
  cache. Map statuses are queried with current authorization. With multiple API
  instances, another instance may retain aggregates for the remainder of that
  30-second window; distributed invalidation is not implemented.
- Attachments are private, limited to 2 MiB, and checked for PNG/JPEG signatures.
  Downloads reauthorize the work order, use generated names and attachment
  disposition, and set `nosniff`. Original filenames are not persisted.
- Backend console logging stays at `Information` for application events by
  default. EF Core's database command category is disabled so SQL statements
  are not printed to the console. Request completion and API error JSON logs
  include `State.CorrelationId`, which matches `X-Correlation-ID` and
  ProblemDetails `traceId`. These log entries omit request bodies, tokens,
  query text, and exception messages. Database failures log the application
  error code, exception types, SQL error number when available, and stack frames
  without source file paths. EF Core's duplicate save and query exception
  events are suppressed because their messages can embed submitted values.
  `/health/live` checks the process; `/health/ready` checks SQL connectivity.
- Authorized CSV export is bounded to 10,000 rows and escapes spreadsheet formulas.

### Architecture decisions

| ADR | Decision | Rationale and trade-off |
|---|---|---|
| 001 | .NET 10 controllers and modular monolith | Clear request boundaries without distributed-service deployment overhead. Modules share a database/context for transactional workflows. |
| 002 | SQL Server + EF Core | Foreign keys, decimal arithmetic, rowversion, SQL locks, migrations, and triggers protect related operational/financial data. SQL Server-specific locking reduces database portability. |
| 003 | Entra delegated bearer authentication; local password cookies for development | Entra remains the production mode with PKCE and database-scoped roles. Local admin sign-in removes registration prerequisites during development, uses hashed credentials/CSRF/lockout, and is forbidden in Production. |
| 004 | Transactional outbox + SQL-locked worker | State/history/audit/notification events commit together; in-app delivery retries without duplicates. External messaging and real-time transport are not included. |
| 005 | Local bounded cache with explicit invalidation | Simple initial deployment. Multi-instance distributed invalidation is deferred and its 30-second staleness is explicit. |

### Tests

With the local-mode application running, verify the deployed website/API/SQL
path (PowerShell 7; prompts for the administrator password):

```powershell
.\scripts\Test-LocalApplication.ps1
```

This checks real sign-in, role-protected reads, map/dashboard data, OpenAPI,
CSRF enforcement, and logout through port 8090. It does not modify business
records, issue statements, or simulate payments. It is an HTTP acceptance
check, not a browser-rendering or complete multi-role end-to-end test.

Frontend checks (Node.js and the configured CFS npm feed required):

```powershell
Set-Location frontend
npm ci --no-audit
npm run typecheck
npm run build
npm test
npm run test:server
Set-Location ..
```

React tests cover configuration failures, local password rejection and repeated
sign-in/sign-out, CSRF-token sharing/reset, Microsoft sign-in initiation, role-scoped
repair controls, payment retry keys, billing-preview invalidation, and workspace
refresh/scope changes. Server tests exercise static hosting, the public runtime
configuration, API token/query forwarding, health proxying, failed-backend
responses, and path/target confinement. These use synthetic data and mocked
identity/API responses; they are not real-tenant browser end-to-end evidence.
Four existing transitive lockfile versions unavailable from CFS were replaced
with older feed-visible `node-releases`, `electron-to-chromium`, `colord`, and
`caniuse-lite` versions. React type definitions were pinned to feed-visible
19.3.0; installs must continue using the configured feed.

Validate the local runtime guard without starting containers:

```powershell
.\scripts\Test-RancherGuard.ps1
```

Its seven simulated-engine cases cover Rancher acceptance, Docker Desktop and
unidentified/disconnected engine rejection, and the explicit headless-CI exception.

With Rancher Desktop running in dockerd (moby) mode and the CLI connected to it,
run from the repository root in PowerShell:

```powershell
.\scripts\Test-Backend.ps1 -KeepResults
```

The runner starts an isolated SQL Server container/network, generates an ephemeral
password, runs the .NET 10 tests, and removes only its own containers/network in a
`finally` block. Every integration test owns a uniquely named
`BuildingOpsTest_*` database. It never uses an in-memory substitute for SQL
constraints or concurrency. Results go to ignored `artifacts/tests`.
Docker images and the NuGet cache are retained for subsequent runs.

With your own dedicated test SQL Server and .NET 10 SDK:

```powershell
$env:TEST_SQL_CONNECTION = '<connection string for a disposable test SQL instance>'
dotnet test .\backend.Tests\backend.Tests.csproj --configuration Release
```

The test principal handler exists **only in the test assembly**. Production
authentication remains Entra JWT validation; local-cookie integration tests use
the actual cookie/password/CSRF pipeline, not the test principal handler.
CI runs the same domain, HTTP
authorization, database, concurrency, and API workflow tests.
The suite also validates the real JWT bearer handler using local synthetic
signing keys (no Entra sign-in), and performs SQL backup, checksum verification,
restore into a separately named disposable database, and restored-data/trigger
checks. Backup files live only in the temporary SQL container.

The original 34-test pass and packaged startup checks ran against Docker Desktop
before the Rancher-only requirement was clarified; those historical results are
not Rancher acceptance evidence. The current **39-test backend suite passed on
Rancher Desktop on 2026-11-30**, including real SQL concurrency, backup/restore,
technician-directory/role-list authorization, billing-preview consistency, and
local password/cookie/CSRF/lockout/disabled-account protection. Local mode is also
verified to reject Production; Entra mode does not expose local-auth endpoints.
Results are retained under `artifacts/tests`. Initial CFS package-download TLS
errors recovered through NuGet retries without a feed bypass or cache workaround.
The complete local-mode deployment and live HTTP sign-in checks also passed.
Real-browser rendering and multi-user Entra acceptance remain separate.
The local runner refuses Docker Desktop; GitHub Actions uses its headless Linux
engine, not Docker Desktop.

### Current local validation (2026-11-30)

| Check | Result |
|---|---|
| `npm ci --no-audit --fund=false` in `frontend` | Passed using CFS |
| `npm run typecheck` | Passed |
| `npm run build` with `CI=true` and `INLINE_RUNTIME_CHUNK=false` | Passed, including linting |
| `npm test -- --watchAll=false --runInBand` | 14 tests passed |
| `npm run test:server` | 3 tests passed |
| Actual production HTML/JavaScript served through the production host | Passed bounded loopback smoke test |
| .NET 10.0.404 Release build and `DomainTests` / `JwtTests` filter | 19 tests passed |
| `.\scripts\Test-Backend.ps1 -KeepResults` on Rancher Desktop | All 39 backend tests passed against isolated SQL Server; 0 failed or skipped; temporary test container/network removed |
| `dotnet format` verification of changed controllers and API tests | Passed |
| `.\scripts\Test-RancherGuard.ps1` | 7 simulated-engine checks passed |
| `docker compose config --quiet` with synthetic configuration | Passed; no containers started |
| PowerShell deployment/test script parsing | Passed |
| `npm audit --audit-level=high` | Unavailable: CFS audit endpoint returned HTTP 429 on both attempts; not an audit pass |
| Full local-mode deployment | Website, API, and SQL containers healthy on Rancher Desktop |
| `.\scripts\Test-LocalApplication.ps1` | Passed against the actual deployment: assets, health, administrator login, 2 properties, map, dashboard, OpenAPI, CSRF, logout |
| Recreate all three application containers, then repeat live acceptance | Passed; buildings, administrator credential, and leases retained in the SQL volume; password sign-in still works |
| Real-browser rendering and multi-role Entra workflows | Not run; Entra registrations are optional for local admin use and remain unconfigured |

### Manual application acceptance

1. Sign in as administrator, inspect the seeded properties/map, and create
   accounts/roles for a manager, resident, and technician in one building.
2. As resident, report a repair. As manager, triage, assign a scoped technician,
   and change status to Assigned. As technician, start/resolve it and add a
   private note. As resident, confirm the note is absent and close the repair.
   Use separate browser profiles for separate Entra users.
3. As manager, preview the previous complete calendar month for a seeded
   building with zero shared costs and a valid due date. With no meters this
   produces rent-only statements. Issue them, then view the resident statement
   and simulate a payment. Refresh and verify the backend balance.
4. Add a meter/tariff and boundary readings before the next unissued billing
   period. Verify missing readings block issuance. Preview and confirm that
   unit totals reconcile before issuing. Issued financial content is immutable.
5. Schedule an announcement, wait for the worker tick, refresh as the targeted
   user, and mark the resulting notification read. Check the manager dashboard,
   audit entries, and CSV export.
6. Change a record ID or sign in with a role scoped to the other building;
   verify protected operations are denied, not merely hidden in navigation.
   Restart the deployment and verify the SQL data remains.

### Requirements traceability and unresolved PDF requirements

Source: the Copilot summary supplied by the project owner, **not the original
DevAcademy 2026-2027 Capstone Requirements v1.4 PDF**. Team size: **four**.
This implementation must not be presented as certified PDF-complete.

| Summary requirement | Implementation / evidence |
|---|---|
| ASP.NET Core .NET 10, modular boundaries, API-only data access | `backend/Modules`, controller routes, EF persistence |
| Identity and scoped roles | Entra bearer validation, development-only local password/cookie authentication, `Access`, accounts/role administration |
| Buildings, floors, units, data-driven maps | Properties module, stored geometry, scoped live map statuses |
| Residents, ownership, leases, occupancy history | Occupancy module; SQL-backed overlapping-lease test |
| Maintenance lifecycle, configurable SLAs, private notes | Maintenance module, rowversion checks, lifecycle and authorization tests |
| Readings, tariffs, shared allocations, statements, simulated payments | Billing module; domain, issue/replay and concurrent-payment tests |
| Announcements and notifications | Audience filters, scheduled publication/expiry, transactional in-app outbox |
| Dashboards, CSV, append-only audit | Communications module; SQL trigger and authorization tests |
| Versioning, OpenAPI, validation, ProblemDetails | `/api/v1`, protected `/openapi/v1.json`, validation/error tests |
| Transactions, retry safety, decimal correctness | EF transactions, locks, unique constraints, allocation/payment tests |
| Scheduled jobs, two cached reads, health/logging | Worker, map/dashboard caches, public health endpoints, JSON logs |
| Migrations, synthetic seed data, real database tests | `Migrations`, `SeedData`, isolated SQL test runner |

Still requires the complete PDF and project decisions:

- The four required Advanced packages, their acceptance criteria, and exact
  mandatory demonstration scenarios were not included in the summary.
- Exact frontend, accessibility, hosting, performance, documentation, and grading
  requirements remain unverified. Real-browser end-to-end testing with configured
  Entra identities and Rancher Desktop remains pending; component/API workflow
  tests are not a substitute for it.
- Confirm maintenance states, role privileges, response-versus-resolution SLA
  definitions, business-hour calendars, reminder timing, and auto-close policy.
- Confirm vacancy, mid-period household changes, meter replacement/rollover,
  tiered tariffs, taxes, currency, statement corrections/credits, refunds, and
  delinquency policies. Unsupported cases currently fail explicitly; issued
  statements cannot be silently edited.
- Provision Entra app registrations/consent and perform a real-tenant sign-in
  acceptance test. Automated tests do not authenticate to any tenant.
- Confirm malware scanning and retention requirements for uploaded images;
  signature validation is not a malware scan.

