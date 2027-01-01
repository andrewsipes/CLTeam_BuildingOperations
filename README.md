# Building Operations - CLTeam Dev Academy

[Features](#current-features) | [Deployment](#start-locally) |
[Testing](#tests) | [API](#api-guide) |
[Dependency licenses](#dependency-licenses) |
[Requirements and remaining work](#requirements-traceability-and-unresolved-pdf-requirements)

## Application

The backend is an ASP.NET Core **.NET 10** controller API, organized as a modular
monolith. It uses **SQL Server**, Entity Framework Core migrations, and
development-only local password sign-in or **server-side Microsoft Entra ID sign-in**.
Both use revocable, secure cookie sessions. The Next.js web app calls the API
and does not connect directly to SQL Server. The web app includes both sign-in modes,
role-scoped navigation, dashboards, data-driven property maps, resident move-in
and lease history, maintenance workflows and attachments, utility readings,
billing previews and simulated payments, announcements, notifications, audit
export, and administration.

The [M1-M7 relational model](docs/architecture/data-model.md) and
[data dictionary](docs/architecture/data-dictionary.md) document the current
SQL schema, access patterns, and deliberate normalization exceptions (DB-C02).
The [DB-C03 integrity evidence](docs/architecture/data-integrity.md) covers SQL
constraints, lease concurrency, migration safety, and focused/full test commands.

The [API module boundaries](docs/architecture/api-module-boundaries.md) and
[Proposed API-style ADR 001](docs/adr/001-controller-modular-monolith.md)
record why this is a controller-based modular monolith, its seven logical
code modules, allowed imports and executable boundary checks.

The [SEC-01 threat model](docs/architecture/threat-model.md) records data flows,
trust boundaries, STRIDE threats, existing mitigations and residual risks.
Its version and review status distinguish source/test evidence from deployment
verification; it is not blanket security or production acceptance.

The local deployment has three long-running containers and a one-shot database initializer:

```text
Browser: http://localhost:8090
    -> HTTP Next.js web app + same-origin API proxy (loopback only)
    -> HTTP ASP.NET Core API (private Compose network; loopback host binding)
    -> SQL Server (persistent named volume, no published database port)
```

### Current features

These features are implemented in the web app or its backend API;
the authorization and setup boundaries below still apply.

| Feature | Current capability |
|---|---|
| Sign-in and permissions | Local password sign-in for development, including optional role-test accounts; optional Entra sign-in; Administrator, BuildingManager, Resident, and Technician roles enforced by the API. |
| Properties and maps | Administrator/manager-only property management; a separate read-only Floor map for each role's authorized buildings, with scoped occupancy/open-maintenance indicators. |
| Residents and leases | People, households, membership, ownership, move-in, leases, and occupancy history; overlapping leases are rejected. |
| Maintenance | Submit (including manager submission on behalf of a resident), triage, assign, start, hold/resume, resolve, confirm, reject/cancel, and resident reopen; configurable categories, priority deadlines, history, resident-visible comments, private staff notes, and private PNG/JPEG attachments up to 2 MiB. |
| Utilities | Meters, dated readings, and effective-dated tariffs; validation for missing, decreasing, duplicate, or incompatible readings. |
| Billing | Rent proration, utility charges, shared costs allocated equally or by floor area, read-only previews, and immutable issued statements. Payments are simulated, retry-safe, and cannot exceed the outstanding balance. |
| Announcements and notifications | Targeted and scheduled announcements, automatic publication/expiry, in-app notifications, and read tracking. No email or Teams delivery. |
| Dashboards and reporting | Role/building-scoped summaries, append-only audit history, and authorized maintenance CSV export. |
| Administration and automation | Account/role administration, manager-scoped resident access invitations, configurable SLA hours/categories/utility types, lease-expiry reminders, overdue checks, and eligible repair auto-closure. |
| Operations | SQL migrations and persistent storage, transactional updates, concurrency checks, bounded caching, health endpoints, structured logs, and correlation IDs. |

**Available immediately in local mode:** `-Seed` creates Aurora Residence and
Cedar Residence, 60 leased units, 123 synthetic people, 12 months of statements,
14 monthly reading boundaries, and 300 repairs covering every state. The demo
accounts are **ana** (Resident, Aurora 4B), **mihai** (Building Manager),
**ioana** (Technician), and **radu** (Administrator). Supply `DEMO_PASSWORD`
privately; there is no default password. See the
[DB-C04 seed and migration runbook](docs/architecture/migrations-and-seed.md)
for reproducibility, replay, upgrade, and review rules.

**Role-based local testing:** the explicit `--seed-role-tests` command below
creates four local role accounts and dedicated workflow fixtures. Additional
accounts created in **People & access** are Entra-linked accounts, not additional
local username/password accounts.

**Not claimed complete:** real payments, external messaging, public-production
hardening, full browser/multi-role acceptance, and the original PDF's unverified
requirements. See the requirements section for the remaining decisions.

### Start locally

Windows users can keep database/demo passwords encrypted outside the checkout
using the [DPAPI setup](docs/operations/secrets-and-identity.md#encrypted-windows-credentials).
After initialization, `.\scripts\Deploy-Rancher.ps1 -RequireLocalSecrets -Seed`
starts the stack with that protected source. Preserve existing passwords when
importing a retained database; do not generate replacements.

Before committing, follow the [secret handling guide](docs/operations/secrets-and-identity.md)
to enable the repository's Gitleaks hook.

Run the quick start from **PowerShell 7.5+ on the Windows host**, not inside WSL.

Prerequisites: a checkout containing this implementation,
**Rancher Desktop** with the **dockerd (moby)** container engine, and available
loopback ports **8090** (website) and **8080** (API). Run the commands below from
the repository root. Do not use Docker Desktop for this project.
Open the website at **http://localhost:8090**. Next.js also logs port 3000
inside the frontend container; that listener is not published to the host.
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
   a separate strong `MSSQL_SA_PASSWORD`, `MSSQL_APP_PASSWORD` (16-128 characters),
   and `DEMO_PASSWORD` (12-128 characters). No Entra registrations or identity
   IDs are needed for this mode.
3. For the **first** deployment, run:

   ```powershell
   .\scripts\Deploy-Rancher.ps1 -Bootstrap -Seed
   ```

   The Bash launcher in WSL also uses HTTP for both local hops; neither
   launcher needs a development certificate.

   The script checks the selected engine is Rancher Desktop, builds the
   services, waits for SQL, applies migrations with a one-shot initializer,
   provisions the limited application login, waits for API/website health, bootstraps
   the administrator, and adds synthetic properties. It does not install a
   container runtime or switch your Docker context. Bootstrap is an explicit,
   one-time operation. It refuses to run when an
   administrator already exists. There are no default passwords, fake production
   tokens, or header-based production authentication shortcuts.

4. Open **`http://localhost:8090`** and sign in as **admin** with the password
   you configured. The synthetic seed contains two buildings with three leased
   residential units each. Inspect **Properties**, **Residents & leases**,
   **Maintenance**, **Billing**, and **Audit & export**.

Bootstrap provisions the initial administrator only. `-Seed` supplies the named
demo sign-ins; the optional role-test setup below supplies separate test accounts. Alternatively,
configure Entra for real identities. A resident also needs household membership
and a current lease; the role-test setup includes both.

Local passwords are stored as salted, iterated password hashes in SQL. Sessions
use HttpOnly, Secure, SameSite=Strict `__Host-` cookies; mutations also require the CSRF token from
`GET /api/v1/auth/csrf` in the `X-CSRF-TOKEN` header. The website handles this
automatically. Use `localhost` for the HTTP website so the browser honors the
Secure loopback cookies; do not substitute `127.0.0.1`. Five incorrect passwords
lock an account for five minutes.
Local mode is rejected in Production. Sessions expire after **30 minutes without
an authenticated API request**, or **1 hour after sign-in**, whichever comes first.
The website returns to sign-in at the server's deadline. API activity extends only
the idle deadline, never the absolute lifetime. `SESSION_IDLE_TIMEOUT_MINUTES`
and `SESSION_MAXIMUM_LIFETIME_MINUTES` configure these limits (defaults 30/60).
Signing out revokes the SQL session, so replaying a copied cookie fails.
Disabling an account revokes all its sessions; enabling it requires a new sign-in.
Passwords, access tokens, ID tokens, and refresh tokens are never put in browser
storage. The session cookie contains only the encrypted application ticket.
Data Protection keys persist in the `operations-keys` volume across redeployments.
Neither SQL data nor password hashes are deleted by container recreation.
Changing `.env` after bootstrap does not reset an existing administrator
password. Changing the SQL password setting also does not automatically change
the password inside an initialized database.

#### Optional local role-test accounts

After deploying the current images, run this explicit setup from the repository
root. It requires both Development and local authentication. Enter the test
password at the prompt; it is passed only to the setup container and stored as a
salted hash, not written to source or `.env`.

```powershell
$secret = Read-Host 'Role-test password (8-128 characters)' -AsSecureString
$env:RoleTests__Password = [pscredential]::new('role-tests', $secret).GetNetworkCredential().Password
try {
    docker compose --project-name clteam-building-operations run --rm --no-deps -e RoleTests__Password backend --seed-role-tests --exit
} finally {
    Remove-Item Env:\RoleTests__Password
}
```

| Username | Only assigned role | Starting point |
|---|---|---|
| `testadministrator` | Administrator, global | Settings, accounts/roles, properties, read-only occupancy and billing, audit |
| `testbuildingmanager` | BuildingManager, Role Test Building | People/leases, invitations, map/layout, triage/assignment, tariffs, billing, announcements |
| `testresident` | Resident, Role Test Building | Unit 101, own meter, unpaid statement, submit/comment/confirm/reopen repairs |
| `testtechnician` | Technician, Role Test Building | Assigned, in-progress, on-hold, and resolved repairs; start/hold/resume/resolve and staff notes |

Use **Role Test Building**. It contains two leased units, a common lobby,
ownership/household data, one unit meter and one shared meter, boundary readings,
a water tariff, unpaid issued statements, repairs in six workflow states, and
role-targeted announcements/notifications. The last complete calendar month is
left unissued so the manager can preview and issue bills. Unit 102 has a resident
without an app account for invitation testing. **Role Test Restricted Building**
is visible only to the administrator, demonstrating building isolation.

Test resident meter submission **before** issuing that last complete month's
bill: choose an unused date inside that month and a cumulative value between
110 and 120. Issuing the bill intentionally locks readings through its end
boundary. The existing older statement remains available for simulated payments.

Setup is repeatable without duplicating fixtures or resetting workflow progress.
It refuses username/identity collisions or changed account credentials/roles
rather than overwriting them. It does not replace the original administrator.
Compare roles in separate browser profiles, or sign out between accounts.

#### Optional dashboard demonstration data

With the four enabled `testadministrator`, `testbuildingmanager`, `testresident`,
and `testtechnician` local logins already present, run:

```powershell
docker compose --project-name clteam-building-operations run --rm --no-deps backend --seed-dashboard-tests --exit
```

This Development/Local-only command creates **Dashboard Demo - Cedar Court** and
**Dashboard Demo - Maple House**. It reuses the test logins without reading,
changing, or requiring their passwords. Existing buildings and records are left
alone. The manager and technician gain their matching roles in both demo
buildings; the resident gains only Cedar Court access and a unit 101 lease.
The administrator already has platform-wide access.

| Dashboard | Initial demonstration data |
|---|---|
| Manager, Cedar Court | 3 of 4 residential units occupied (75%), plus a common lobby; 6 open requests across all 6 open statuses and 4 priorities; 2 unresolved SLA breaches; ageing counts 3 / 2 / 1 for up-to-7 / 8-to-30 / over-30 days; 2,200 outstanding across 3 statements; cumulative 30/60/90-day lease counts 1 / 2 / 3; 2 of 3 meters missing a current-month reading. |
| Manager, Maple House | 1 of 2 units occupied (50%); 1 assigned request; no issued balances. Use the building selector to compare scopes. |
| Technician | Cedar Court has 3 actionable assignments: one due at seed time today, one overdue from three days ago, and one on hold with a future deadline. Resolved and closed examples stay out of the actionable queue. Maple House has a separate future assignment. |
| Resident | Cedar Court unit 101, 5 open personal requests, latest statement 1,250 with 300 paid and 950 remaining, current water reading, and 2 published notices. The technician-only notice and Maple House data are not visible. |
| Administrator | Existing users counted by role, both demo buildings, explicitly labeled demo-seeding audit events, and actual worker health. The seed does not fabricate background-job runs, successes, or failures. |

Dates are relative to the **first execution**, using UTC. Due-today display uses
the browser's local timezone and includes deadlines already passed today.
Counts naturally change as time passes or workflows are exercised. Running the
command again does not duplicate records, refresh dates, reset workflow progress,
or restore hidden dashboard modules. Use **Reset layout** if personal settings
hide a module you want to inspect. Do not delete existing data to rerun this seed.

Dashboards have one named module picker and drag-and-drop grid per account.
Only widgets authorized for the account's roles in the selected building, plus
shared notifications and profile widgets, are offered. Required modules start
enabled and can be restored with **Reset layout**. Width, height, visibility,
and placement save to the signed-in account across browsers/devices and follow
it between buildings; permissions and displayed data remain independently scoped.
The account layout replaces the earlier browser-only, separate role layouts.
Failed saves keep an explicitly unsaved draft with a retry option. Concurrent
edits require reloading saved account state rather than silently overwriting it.

All roles are independent, not hierarchical: administrator read-only billing and
technician inability to triage, for example, are intentional. Local accounts
cannot test Entra authentication or an invited real identity's sign-in.
In Local mode, managers can instead use **Invite resident with local login** to
create a working resident login after move-in. Administrators can use **Create
local login** for a person and then grant roles from the user list. Neither flow
overwrites passwords, re-enables an account, or sends email. The advanced
Microsoft invitation connects an existing Entra identity. Payments remain
simulated, and announcements/notifications are in-app
only. Scheduled publication, reminders, overdue checks, and repair auto-closure
depend on their configured dates/deadlines and the approximately 30-second worker
cycle; immediate manual confirmation/reopen repairs are not seeded for immediate
auto-closure.

The local invitation form creates a new login; it cannot invite an existing local
account into another building. For existing accounts such as `testresident`, an
administrator grants the Resident role and building through **People & access >
Manage roles**. The building manager then adds that person to a household and
records the unit lease in **Residents & leases**. A role grant does not create
household membership or a lease.

Residents and technicians do not see **Properties** and cannot open that route
directly. Their permitted **Floor map** remains separate and read-only; it does
not expose the property inventory or editing controls. Residents view their own
lease history under **Residents & leases**.

#### Test every permission after an operational reset

The reset preserves accounts and passwords but removes building-scoped roles,
leases, buildings, and repairs. Do not rerun the role-fixture seeder over those
retained identities: it deliberately refuses collisions. The following setup is
available entirely in the UI and is not run automatically during deployment.

1. Sign in as `testadministrator`. In Properties, create a test building.
   In People & access, use each user's **Manage roles** dialog to grant
   `testbuildingmanager` BuildingManager, `testresident` Resident, and
   `testtechnician` Technician in that building. Leave the administrator global.
2. Sign in as `testbuildingmanager`. Add a floor, residential units 101 and 102,
   and a shared Lobby. In Residents & leases, create a household, add the
   existing Test Resident as a member, and lease 101 to that household. The
   resident is now selectable because of the administrator's building grant;
   do not create a replacement person or identity.
3. Use dates spanning the previous complete calendar month through a future
   date for membership and leases. Record occupancy for the existing-household
   lease. Use **Move in a new resident** for 102, which creates its household,
   member, lease, and occupancy together. Both residential units must have
   leases before billing the whole building.
4. Optionally select the new 102 resident in **Invite resident with local
   login**. Enter a new username and an eight-or-more-character password.
   The new user can immediately sign in with only Resident access in this
   building. The existing four test passwords are unchanged.
5. Use separate browser profiles, or sign out between test accounts. The table
   below identifies each permission's UI workflow and expected boundary.

| Permission | Test workflow and expected result |
|---|---|
| Users, roles, buildings | Administrator grants/changes/revokes roles and enables/disables users; manager can invite only a resident of their building, never grant arbitrary roles. |
| Properties and layout | Administrator creates buildings; administrator/manager edits authorized layouts. Unused units and empty floors can be deleted; only administrator deletes unused buildings. Referenced history produces an explanatory conflict, not a cascade. |
| Map | Administrator sees all; manager sees their buildings; resident gets the map without other residents' private data; technician sees buildings containing assigned repairs. |
| People, ownership, leases | In Residents & leases, manager/administrator sees Existing leases with resident names, household, unit, dates, rent, and date status. Names reflect membership overlapping the lease period, not unrelated past/future members. Only the manager can choose Change lease. Manager also records owners, edits ownership/membership/occupancy dates, and renames households. Residents keep their own read-only lease history. Issued lease rent/periods and financial access cannot be rewritten. |
| Submit repair | Resident's dropdown contains their current unit and shared spaces only. Manager can submit on behalf of an eligible resident; administrator can submit directly. Technician cannot submit. |
| Triage, assign, reject | Administrator/manager opens a submitted repair, chooses Triage repair, then saves Assign technician. Assignment sets the technician and moves Triaged work to Assigned atomically; there is no separate handoff button. Existing Triaged tickets with a technician need their assignment saved once. Reject a separate unstarted repair with Reject repair; it displays Rejected (the API keeps the existing Cancelled status). |
| Start, hold, resolve | Only the assigned technician starts, holds, resumes, and resolves the assigned repair. |
| Ticket progress and notes | Ticket details display the assigned technician, current status, and named status-history entries. Public comments show their author; private staff notes show their author through the separate staff-only API and never appear in resident responses. |
| Public comments | Manager, reporting resident, and assigned technician can post within scope; administrator can read only. |
| Internal notes | Manager/assigned technician can post; administrator can read; resident cannot see or retrieve them. |
| Confirm/reopen | Reporting resident opens their resolved repair and chooses Reopen repair within seven days; technician resolves it again; resident chooses Confirm and close. Other roles cannot confirm. Refresh repair after switching accounts or another person updates it. |
| Meters/readings | Manager adds/edits meters; resident submits/reads their unit's readings, not shared meters. Record a final reading, retire a meter, and split billing at its retirement date; later periods no longer require that meter. Readings are retained. |
| Tariffs/common expenses/billing | Manager adds an effective-dated tariff and previews/issues a completed period with shared costs. Each active meter needs start/end readings. Administrator can inspect but cannot issue or change charges. |
| Statements/payments | Resident sees/pays their household's statement using a simulated payment. Manager manages building statements/payments; administrator reads only. Issued financial content is immutable. |
| Announcements | Administrator/manager schedules, edits, and withdraws a notice. Targeted resident/technician can read published notices, never edit. Withdrawal prevents publication or republication; changing a published audience requires a new notice. |
| Notifications | Generate repair, announcement, or statement activity, wait up to the worker's next tick, and mark personal notifications read. No role sees another account's inbox. |
| Audit | Administrator sees all; manager sees managed-building changes and CSV export; resident/technician have no access. |
| Dashboards | Compare platform totals, managed-building totals, resident personal records, and technician personal queue. |
| Configuration | Administrator changes SLA/category/utility settings; manager can read; resident/technician cannot access settings. |

Use dates inside an unissued period for readings; issuing a bill deliberately
locks readings through its ending boundary. A meter with readings cannot change
scope or utility: retire it and create a replacement. Rent changes to already
billed leases require ending the old lease at or after the last billed boundary
and creating a new lease, rather than altering issued history.

External limitations remain explicit: no real bank processing or email delivery
is implemented. Real Microsoft sign-in requires an Entra application registration
and server secret; local-login tests do not validate that external integration.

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
connectivity. API routes start at `/api/v1` on that same browser origin.
The API is also available at `http://localhost:8080` for direct API testing.
Both modes require the sign-in cookie; bearer tokens are not accepted.
This also applies to `GET /openapi/v1.json`.
The generated [OpenAPI v1 contract](docs/openapi/v1.json) is versioned with the
source and documents the cookie session shared by both sign-in modes.

#### Interactive API documentation

For interactive Swagger UI with local authentication, sign in at
**http://localhost:8090** and open **http://localhost:8080/swagger** in the same
browser. Use `localhost` for both URLs so the browser sends the existing session
cookie. Entra sign-in is verified on deployed HTTPS as described in the
[frontend guide](frontend/README.md#frontend-https-and-cookie-sessions). Swagger UI and its
OpenAPI document both require that session; no separate sign-in is needed. For
write requests, fetch a fresh token from `GET /api/v1/auth/csrf` after
signing in and enter it under `Csrf` in **Authorize**. The browser sends the
cookies; do not paste a session cookie into the UI.

Swagger UI is served only in the ASP.NET Core `Development` runtime environment,
even when the container was built with `-c Release`. It is not served in
`Production`, `Release`, or other runtime environments. Microsoft sign-in also
uses the session cookie; API access tokens are not exposed to the browser.

#### Regenerate the API contract

After changing API metadata or payloads, regenerate the contract from the
repository root with PowerShell 7 and the .NET 10 SDK:

```powershell
.\scripts\Update-OpenApi.ps1
```

Export does not need SQL Server or Entra credentials. Include the generated
JSON in the same change; the backend tests check it against the current generator.

#### Verify a deployment

```powershell
Invoke-WebRequest http://localhost:8090/health/ready
.\scripts\Test-LocalApplication.ps1
```

The health endpoint must return HTTP 200. In local mode, the second command
prompts for the administrator credentials and checks sign-in over HTTP on
loopback, protected property/map/dashboard reads, OpenAPI, CSRF enforcement, and
logout. Then open **http://localhost:8090** in a browser to exercise the screens.
This check does not replace browser acceptance testing.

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
| `ENTRA_WEB_CLIENT_ID` | Confidential Web application's client ID |
| `ENTRA_WEB_CLIENT_SECRET` | Web application's secret; server configuration only |
| `PUBLIC_ORIGIN` | Deployed frontend's public HTTPS origin |
| `BOOTSTRAP_ADMIN_OBJECT_ID` | Initial administrator user's Object ID |

Entra sign-in requires HTTPS in the browser and is not part of local HTTP
Compose testing. In deployed environments, omit `Auth__AllowLocalHttp` and set
the frontend's `BACKEND_BASE_URL` to the backend HTTPS origin.

Configure a **Web**, not SPA, redirect URI:
**`https://<frontend-host>/api/v1/auth/microsoft/callback`** using the deployed
frontend hostname. The backend handles authorization-code
flow with PKCE and validates the identity server-side, including signature,
issuer, tenant, audience, expiry and user object ID. Only `openid profile` is
requested; tokens are not saved to the authentication ticket or browser storage.
The browser receives an application session cookie, not an API/Graph token.
Entra controls password policies, throttling and identity sign-in lifetime;
the application independently enforces its 30-minute/1-hour session limits.
The sign-in handshake is limited to five minutes; provider identity-token
expiry is validated with a one-minute clock skew. Provider token lifetimes are
not used to extend application sessions.
App logout revokes the application session, not the user's Microsoft-wide SSO.
Existing SPA registrations must be replaced or configured for this server-side
Web flow before real Microsoft sign-in can be tested.

Bootstrap does not overwrite existing administrators. If switching an already
initialized local database to Entra mode, use the authorized accounts editor
first to provision the intended Entra administrator and its Administrator role,
then redeploy without `-Bootstrap`.

#### Production status

This Compose deployment is for **local development/demo**, not a hardened public
internet deployment. For production, use Entra authentication and enforce
HTTPS at ingress. For separate App Services, follow the
[HTTPS Only and backend slot configuration](frontend/README.md#frontend-https-and-cookie-sessions)
instead of configuring proxy IPs or trusting forwarding headers. Use a least-privilege runtime database login
separate from the migration owner, supply configuration from a secret store,
set `Cors:Origins` to the exact public frontend origin(s) (unsafe requests with
a supplied Origin outside this allowlist are rejected), restrict `AllowedHosts`,
and persist ASP.NET configuration outside the image. Compose uses SA and a trusted self-signed SQL certificate
**only for local development**. Do not expose the database port.

### API guide

| Area | Routes and behavior |
|---|---|
| Identity | `GET /me`; administrator-only `/people`, `/accounts`, `/accounts/{id}/status`, `/accounts/{id}/roles`; shared `/auth/csrf`, `/auth/session`, `/auth/logout`; local-only `/auth/login`; Entra-only `/auth/microsoft` |
| Properties | `/buildings`, `/buildings/{id}`, `/buildings/{id}/floors`, `/buildings/{id}/units`, `/buildings/{id}/map` |
| Occupancy | `/buildings/{id}/people`, `/buildings/{id}/residents` (scoped directory and atomic move-in), `/buildings/{id}/households`, `/buildings/{id}/leases` (named staff-only choices), `/buildings/{id}/resident-invitations`, `/households` (requires `buildingId`), `/households/{id}/members`, `/units/{id}/owners`, `/units/{id}/leases`, `/leases/{id}/occupancy`, `/units/{id}/occupancy` |
| Maintenance | `/work-orders`, `/{id}`, `/{id}/transitions`, `/{id}/assignment`, `/{id}/priority`, `/{id}/comments`, `/{id}/internal-notes`, `/{id}/attachments` |
| Utilities | `/meters`, `/meters/{id}/readings`, `/tariffs` |
| Billing | `POST /billing-runs/preview`, `GET/POST /billing-runs`, `/statements`, `/statements/{id}`, `POST /statements/{id}/simulated-payments` |
| Communications | `/announcements`; paginated `/notifications`; `/notifications/unread-count`; `POST /notifications/{id}/read`, `POST /notifications/{id}/unread`, and `POST /notifications/read-all` |
| Reporting | `/dashboard`; `/dashboard/resident` and `/dashboard/manager` (required `buildingId`); `/dashboard/administrator` (optional `buildingId`); `/audit`; `/buildings/{id}/work-orders.csv` |
| Settings | `/settings/sla`, `/settings/sla/{priority}`, `/settings/catalog`, `/settings/catalog/{id}`; enabled maintenance categories at `/maintenance-categories` |

### API conventions (BE-C02)

The [canonical API conventions](docs/architecture/api-conventions.md) cover
ARC-08's complete topic set, including unsupported HTTP header behavior and
date/money formats. Keep that reference, OpenAPI, client types, and focused
tests synchronized for API-affecting changes; see its automated check/report commands.

All paths above are relative to `/api/v1`. Use plural resource collections
and nest resources when the parent determines their scope. Use `GET` to read,
`POST` to create or execute a command, `PUT` to update a named resource, and
`DELETE` to remove it. See [OpenAPI](docs/openapi/v1.json) for each operation.

- A first-time create returns `201 Created`, the existing JSON result, and a
  `Location` identifying the **new resource**, not its collection. A move-in
  identifies the resulting lease; billing issuance identifies the billing run.
  `Location` is not a new read grant: follow it with `GET` only when OpenAPI
  exposes that method. Otherwise use the documented detail or collection read.
- Successful billing, simulated payment, and Entra resident-invitation replays
  return `200 OK`, without `Location`. A billing preview also returns `200`
  and does not persist a run. Updates with a result return `200`; operations
  with no response body, such as marking a notification read, return `204`.
- Paginated lists use one-based `page` (default 1) and `pageSize` (default 25,
  maximum 100). Responses include `items`, `pageNumber`, `pageSize`, and the
  filtered `total`. Apply authorization and filters before paging, with a
  deterministic order and an ID tie-breaker where the sort key can repeat.
- Name filters by their field (`buildingId`, `status`, etc.); use `search`
  for free text and `sort` for a supported order. Work orders accept `newest`
  (default), `oldest`, or `due`; audit accepts `newest` (default) or `oldest`;
  properties support `search` with fixed name ordering. Unknown sort values
  and invalid pagination return `400`; fixed-order lists do not offer `sort`.
- API errors use [RFC 9457 Problem Details](https://www.rfc-editor.org/rfc/rfc9457)
  (`application/problem+json`) with safe details and a `traceId`. Validation
  errors include field messages; domain errors use stable problem types.

[Contract tests](backend.Tests/ApiContractTests.cs) verify published responses
and headers; [SQL-backed API tests](backend.Tests/ApiTests.cs) verify first-time
creates and retries, a readable `Location`, pagination, filters, and errors.

Notification history and unread counts are scoped to the signed-in account.
`POST /notifications/read-all` marks only that account's unread notifications
as read. Meter-reading events notify other building managers and administrators.

Malformed JSON and invalid query values return `400` validation ProblemDetails
with field errors, without echoing rejected values or parser details. A
well-formed request can still return `422`, for example a future-dated meter
reading or retirement (`future_reading` or `future_retirement`), an invalid
announcement publication/expiry interval (`invalid_announcement`), or an end
date at or before the start for membership, ownership, lease creation, move-in,
or occupancy (`invalid_dates`, `invalid_lease`, or `invalid_occupancy`).
A conflict with stored data, such as a decreasing reading
(`non_monotonic_reading`), an overlapping lease (`lease_overlap`), leasing common
space (`invalid_lease`), or recording occupancy against a cancelled lease or
outside its period (`invalid_occupancy`), returns `409`, as does editing an
expired or withdrawn announcement (`invalid_announcement`). Error responses use
`X-Correlation-ID` for support; when the client accepts ProblemDetails, its
`traceId` matches that header. Stack traces and raw database exceptions are not
part of the API response.

Roles are additive, not hierarchical: Administrator is **not** a manager,
resident, or technician. Administrator has global read access but can write
only identity/access, properties/layouts, maintenance submission/triage/assignment,
announcements, and configuration. It cannot change occupancy, billing, readings,
comments, or staff notes unless separately granted an applicable role.
Building managers operate only in assigned buildings. Technicians see only work
assigned to them in an authorized building; maps require at least one such assignment.
Residents report issues for current leased units or their building's common
spaces and see their own requests. Resident financial history follows the
household during the billed period, not the next tenant of the unit.
An authenticated Microsoft identity by itself grants no application role.

Administrators use **People & access** and the user list's **Manage roles** button
to select a user by name, view assigned
roles, choose **Edit**, change the role/building, and click **Save changes**.
The dialog confirms successful saves; reopening or reloading shows persisted
assignments. **Grant Role** adds an assignment; existing roles can be revoked.
There is no duplicate user dropdown. The list also provides **Enable account**
and **Disable account**; disabling preserves roles/business records and prevents
existing and new sign-ins. Administrators cannot disable themselves.
Role updates use `PUT /accounts/{id}/roles/{roleId}` with the current assignment
version to reject concurrent edits. Administrators cannot remove their own
administrator access. Ordinary screens show names rather than internal IDs;
Entra identity linking remains in advanced setup because it needs a directory
object ID.

| Capability | Administrator | Building Manager | Resident | Technician |
|---|---|---|---|---|
| Users, roles, building assignments | Manage | Invite own-building residents only | None | None |
| Buildings, floors, units, layouts | Manage | Edit own buildings | None | None |
| 2D floor map | All buildings | Own buildings, full detail | Own building, no other residents' personal data | Buildings with assigned work |
| People, ownership, leases | Read | Manage own buildings | Read own | None |
| Submit maintenance | Yes | Yes, including on behalf of residents | Own unit/common spaces | None |
| Triage, assign, reject | Yes | Own buildings | None | None |
| Start, hold, resolve | None | None | None | Assigned only |
| Resident-visible comments | Read | Read/write own buildings | Own requests | Assigned |
| Internal notes | Read | Read/write own buildings | Never | Assigned |
| Confirm/reopen | None | None | Own resolved requests | None |
| Meters/readings | Read | Manage own buildings | Submit/read current own unit | None |
| Tariffs, common expenses, billing runs | Read | Manage own buildings | None | None |
| Statements/payments | Read | Manage own buildings | Read own; simulated payment | None |
| Announcements | Manage all | Manage own buildings | Read targeted | Read targeted |
| Notifications | Own | Own | Own | Own |
| Audit | All | Own buildings | None | None |
| Dashboard | Platform | Building | Personal | Personal queue |
| SLA/categories/utility types | Manage | Read | None | None |

Resident invitations provision a Resident role for an Entra identity attached
to a person with a current or scheduled lease and overlapping household
membership in the manager's building. They do not create an Entra
user or send email. Managers cannot grant staff/admin roles, rebind an existing
identity, or re-enable a disabled account. Property/person/household operations
and direct API calls enforce scope independently of navigation controls.

The `RolePermissionMatrix` and `BuildingPersonScope` EF migrations add the
configuration catalog, optional maintenance category, and building-scoped people
and households. Existing lease/ownership links still determine legacy record
scope; existing meter/tariff utility names are carried into configuration.
Include both migrations when rebuilding/updating the API. Startup applies
pending migrations. The local Rancher deployment has been updated with both.

The maintenance lifecycle is:

```text
Submitted -> Triaged -> Assigned -> InProgress -> Resolved -> Closed
                                      |  ^          |
                                      v  |          +-> InProgress (resident reopens)
                                     OnHold
                 \          \
                  +----------+-> Cancelled
```

Unstarted submissions can be rejected using **Reject repair** (displayed as
**Rejected**, stored as the existing `Cancelled` API status). Managers and
administrators triage, assign, and reject; an assigned
technician starts, holds, resumes, and resolves assigned work. A resident may
choose **Confirm and close** or **Reopen repair** only on their own resolved request.
Reopening is allowed for seven days after resolution; the API enforces the deadline
even before the background worker runs. Automatic closure waits at least seven days,
including for existing three-day deadlines, or longer if the configured policy requires it.
Managers and administrators
cannot execute work or confirm/reopen requests solely through their staff role.
Requests reported by a staff-only account have no resident confirmation action;
to test resident confirmation, submit as the resident or have a manager choose
that resident in **On behalf of resident**. **Refresh repair** reloads updates
made by another person. Closed/rejected work is terminal; further problems need
a new request. Holding work does not pause the elapsed SLA.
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
  Failures roll back, emit a sanitized error, and retry next tick. The administrator
  dashboard reports observed starts, completions, failures, and staleness for this
  API instance since restart, plus the global pending-notification count. This is
  not durable execution history or a cluster-wide health guarantee.
- Map geometry and the legacy `/dashboard` aggregates use an API-local
  `IMemoryCache` with a 30-second expiration. Successful writes and job runs
  invalidate it after commit. Map statuses are queried with current
  authorization, and role-dashboard endpoints remain live. Other API instances
  can serve older results until their own entries expire. See the
  [BE-C07 local cache smoke test](docs/specs/be-c07-read-cache.md#local-rancher-smoke-test)
  for opt-in hit/miss logs.
- Role dashboard summaries are live, read-only projections with exact role and
  building checks. Resident units, meters, and statements remain personal even
  with additional staff roles; latest statements use the billing run's issue
  time and balances deduct recorded payments. Manager widgets cover current
  leases, 30/60/90-day expiry windows, work status/priority/ageing, balances,
  tariffs, and recent billing runs. Missing readings means active meters without
  a reading in the current UTC calendar month, not billing-period completeness.
  Administrator account/configuration/job figures remain platform-wide when a
  building filter narrows the building overview and audit. Frontend data widgets
  share loading/error presentation; independent queues, maps, news, audit, and
  notifications can still load when a role summary fails.
- The technician dashboard lists only the signed-in technician's open assignments
  in the selected building, with combined status, priority, search, due-today and
  overdue filters and ten-row pagination. Counts cover the whole open queue;
  deadlines use browser-local time. Start, hold, resume and resolve reuse the
  detail view's lifecycle rules and send the current row version to the existing
  authorized API. Locations and the read-only map exclude occupancy and highlight
  only that technician's open work; notes and photos remain in work-order detail.
- Attachments are private, limited to 2 MiB, and checked for PNG/JPEG signatures.
  Downloads reauthorize the work order, use generated names and attachment
  disposition, and set `nosniff`. Original filenames are not persisted.
- Backend console logging stays at `Information` for application events by
  default. Only `Program`, `BuildingOperations.*` and host-lifetime categories
  are permitted; framework HTTP, identity, EF and backchannel logs remain
  excluded even under provider-specific Trace overrides. JSON console scopes
  stay disabled to exclude ambient request paths. Request completion and API error JSON logs
  include `State.CorrelationId`, which matches `X-Correlation-ID` and
  ProblemDetails `traceId`. These log entries omit request bodies, tokens,
  query text, and exception messages. Database failures log the application
  error code, exception types, SQL error number when available, and stack frames
  without source file paths. Security events log failed sign-ins, permission
  denials and committed role changes using safe IDs and correlation, not
  contact values or audit change sets. Previously unannotated 401/403 denials
  reuse the existing audit writer without duplicating annotated failures.
  See [security logging and its limits](docs/architecture/audit-capture.md#sec-10-security-event-coverage-2026-12-18).
  `/health/live` checks the process; `/health/ready` checks SQL connectivity.
- Authorized CSV export is bounded to 10,000 rows and escapes spreadsheet formulas.

### Privacy and retention

Use synthetic data only. Residents can read their own stored contact details in
**My profile & access**. See [SEC-13 privacy and retention](docs/operations/privacy-and-retention.md)
for field purposes, lifecycle rules and the erasure design. Logical deletion is
not erasure, and no automated retention or erasure job is provided.

### Architecture decisions

| ADR | Decision | Rationale and trade-off |
|---|---|---|
| 001 | .NET 10 controllers and modular monolith | Clear request boundaries without distributed-service deployment overhead. Modules share a database/context for transactional workflows. |
| [002](docs/adr/002-database-engine-and-hosting.md) | SQL Server 2022 + EF Core on local Rancher Compose | DB-C01 compares SQL/NoSQL and hosting options against consistency, query patterns, and confirmed team familiarity. Transactions, domain rules, and SQL constraints protect financial/lease invariants; single-host operation and SQL-specific locking are explicit trade-offs. |
| 003 | Server-side Entra authorization-code/PKCE and revocable cookie sessions; local password sign-in for development | HttpOnly/Secure/SameSite cookies, no browser token storage, CSRF, SQL revocation, 30-minute idle and 1-hour maximum lifetime. Local sign-in uses hashed credentials/lockout and is forbidden in Production. |
| 004 | Transactional outbox + SQL-locked worker | State/history/audit/notification events commit together; in-app delivery retries without duplicates. External messaging and real-time transport are not included. |
| [005](docs/adr/005-local-read-cache.md) | Local read cache with explicit invalidation | Simple initial deployment. Multi-instance distributed invalidation is deferred and its 30-second staleness is explicit. |

### Dependency licenses

ARC-10 permits Microsoft products, software under an OSI-approved license,
or an explicit jury-approved exception. See the
[vetting checklist](docs/dependency-vetting.md) before adopting a dependency.
This inventory records the main platforms and all direct npm and NuGet
versions at [Preview `13c0c9e`](https://github.com/andrewsipes/CLTeam_BuildingOperations/commit/13c0c9ea99fc724ab39c28c3f8bfd34659e659af),
checked on 2026-12-08. [Release `aab77de`](https://github.com/andrewsipes/CLTeam_BuildingOperations/commit/aab77de6d2835ee912275f60838b47f1be38e484)
has the same direct package versions except that it does not yet include
`openapi-typescript`. The NuGet review covers the resolved `net10.0` graphs;
this is not a released-image SBOM.

| Main platform | Version or source | License or terms |
|---|---|---|
| .NET SDK and ASP.NET Core | SDK `10.0.405` and runtime `10.0.16`; MCR digests in the [backend Dockerfile](backend/Dockerfile) | Microsoft product; [.NET MIT terms and notices](https://github.com/dotnet/dotnet/blob/main/LICENSE.TXT). Base image components have their own terms. |
| Microsoft SQL Server | SQL Server 2022, `2022-latest` in [Compose](docker-compose.yaml); the registry returned `sha256:11927f5edc5122658e90b3a80ee36e8aef779310bf771415c1d89271859c73fd` on 2026-12-08 | [Microsoft SQL Server terms](https://www.microsoft.com/en-us/sql-server/sql-server-2022-pricing). Developer edition is for non-production use. The tag is mutable; record the digest and edition of the actual deployment separately. |
| Microsoft Entra ID | Hosted identity service; no package version | Microsoft product under the applicable [Microsoft Product Terms](https://www.microsoft.com/licensing/terms/product/ForOnlineServices/all). |
| Node.js and frontend images | 2026-12-22 amendment: Node.js [`24.23.0`](https://github.com/nodejs/node/blob/v24.23.0/LICENSE) on Alpine 3.25 for build and the cleaned runtime filesystem; exact digest in the [frontend Dockerfile](frontend/Dockerfile) | Node.js: MIT plus bundled notices; [docker-node at the exact source revision](https://github.com/nodejs/docker-node/blob/805b69a35b265509ab9ce22d404282825c0d1a50/LICENSE): MIT. Alpine components have separate OSI-approved terms, including musl MIT and GCC runtime-library terms; see [exact-image vetting and approval](docs/dependency-vetting.md#frontend-musl-base-2026-12-22). This supersedes the historical Debian Distroless frontend row only. |
| Rancher Desktop and Docker Compose | Local tooling; installed versions are not pinned in the repository | [Rancher Desktop](https://github.com/rancher-sandbox/rancher-desktop/blob/main/LICENSE) and [Docker Compose](https://github.com/docker/compose/blob/main/LICENSE) projects: Apache-2.0. Check the installed builds and their bundled notices separately. |

**CI scanner tooling (SEC-08, 2026-12-15).** Trivy `0.70.0` and direct
`aquasecurity/setup-trivy@3fb12ec12f41e471780db15c232d5dd185dcb514`
(v0.2.6) use Apache-2.0 at their exact source revisions. See the
[artifact/maintenance evidence and review-stage approval](docs/dependency-vetting.md#sec-08-direct-ci-installer-review-stage-approval).
These are CI tools, not additions to the application package counts below.

**Frontend.** The published archives for the [direct npm dependencies](frontend/package.json)
matched the registry and [lockfile](frontend/package-lock.json) digests.
Licenses below are the exact artifact's declarations; the ESLint Next
configuration uses the [MIT license at the exact upstream tag](https://github.com/vercel/next.js/blob/v16.4.6/license.md).

| Scope | Exact npm package versions | License |
|---|---|---|
| Runtime | [`next@16.4.6`](https://www.npmjs.com/package/next/v/16.4.6); [`react@19.3.0`](https://www.npmjs.com/package/react/v/19.3.0); [`react-dom@19.3.0`](https://www.npmjs.com/package/react-dom/v/19.3.0) | MIT |
| Styles and build | [`tailwindcss@4.3.3`](https://www.npmjs.com/package/tailwindcss/v/4.3.3); [`@tailwindcss/turbopack@4.3.3`](https://www.npmjs.com/package/@tailwindcss/turbopack/v/4.3.3) | MIT |
| Compiler | [`typescript@5.9.3`](https://www.npmjs.com/package/typescript/v/5.9.3) | Apache-2.0 |
| Types | [`@types/node@20.19.43`](https://www.npmjs.com/package/@types/node/v/20.19.43); [`@types/react@19.3.3`](https://www.npmjs.com/package/@types/react/v/19.3.3); [`@types/react-dom@19.3.0`](https://www.npmjs.com/package/@types/react-dom/v/19.3.0) | MIT |
| API code generation | [`openapi-typescript@7.13.0`](https://www.npmjs.com/package/openapi-typescript/v/7.13.0) | MIT |
| Lint and format | [`eslint@9.39.5`](https://www.npmjs.com/package/eslint/v/9.39.5); [`eslint-config-next@16.4.6`](https://www.npmjs.com/package/eslint-config-next/v/16.4.6); [`prettier@3.10.1`](https://www.npmjs.com/package/prettier/v/3.10.1) | MIT |
| Tests | [`vitest@4.1.12`](https://www.npmjs.com/package/vitest/v/4.1.12); [`jsdom@27.4.0`](https://www.npmjs.com/package/jsdom/v/27.4.0); [`@testing-library/dom@10.4.2`](https://www.npmjs.com/package/@testing-library/dom/v/10.4.2); [`@testing-library/jest-dom@6.9.1`](https://www.npmjs.com/package/@testing-library/jest-dom/v/6.9.1); [`@testing-library/react@16.3.3`](https://www.npmjs.com/package/@testing-library/react/v/16.3.3) | MIT |

**FE-C11 test-tool update (2026-12-14).** The development and CI suite uses
[`@playwright/test@1.65.2`](https://www.npmjs.com/package/@playwright/test/v/1.65.2),
with `playwright` and `playwright-core` at `1.65.2`, under the
[Apache-2.0 license](https://github.com/microsoft/playwright/blob/v1.65.2/LICENSE).
The browser and test tooling are not shipped in the runtime image.

**Development transitive security patches (2027-01-01, PR #382).** The approved
overrides pin [`ws@8.23.4`](https://www.npmjs.com/package/ws/v/8.23.4) and
[`js-yaml@4.3.3`](https://www.npmjs.com/package/js-yaml/v/4.3.3) for the existing
jsdom and ESLint/OpenAPI graphs. The exact published archives' SHA-512 digests
and MIT license files were verified before installation; retain their copyright
and permission notices if redistributing them. See the
[identity, maintenance and approval record](docs/dependency-vetting.md#m7-05-ci-dependency-patches-2027-01-01).
This supplements the dated direct-package inventory above, without changing its
historical versions or claiming a complete released-image license review.

**Backend.** Verified the exact installed package metadata in the NuGet
archives for the [API](backend/backend.csproj) and [test project](backend.Tests/backend.Tests.csproj).

| Scope | Exact NuGet package versions | License |
|---|---|---|
| API and contract export | [Microsoft.AspNetCore.OpenApi](https://www.nuget.org/packages/Microsoft.AspNetCore.OpenApi/10.0.12), [Microsoft.AspNetCore.Authentication.OpenIdConnect](https://www.nuget.org/packages/Microsoft.AspNetCore.Authentication.OpenIdConnect/10.0.12), [Microsoft.Extensions.ApiDescription.Server](https://www.nuget.org/packages/Microsoft.Extensions.ApiDescription.Server/10.0.12): `10.0.12` each | MIT |
| Persistence and health | [Microsoft.EntityFrameworkCore.SqlServer](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.SqlServer/10.0.12), [Microsoft.EntityFrameworkCore.Design](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Design/10.0.12), [Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore](https://www.nuget.org/packages/Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore/10.0.12): `10.0.12` each | MIT |
| API UI and cryptography | [Swashbuckle.AspNetCore.SwaggerUI `11.0.1`](https://www.nuget.org/packages/Swashbuckle.AspNetCore.SwaggerUI/11.0.1); [System.Security.Cryptography.Pkcs `10.0.13`](https://www.nuget.org/packages/System.Security.Cryptography.Pkcs/10.0.13); [Microsoft.Bcl.Cryptography `10.0.16`](https://www.nuget.org/packages/Microsoft.Bcl.Cryptography/10.0.16) | MIT; [security pin vetting and approval](docs/dependency-vetting.md#db-c04-security-pin) |
| Test host and SDK | [Microsoft.AspNetCore.Mvc.Testing `10.0.12`](https://www.nuget.org/packages/Microsoft.AspNetCore.Mvc.Testing/10.0.12); [Microsoft.NET.Test.Sdk `17.12.0`](https://www.nuget.org/packages/Microsoft.NET.Test.Sdk/17.12.0) | MIT |
| Test framework and runner | [xunit `2.9.3`](https://www.nuget.org/packages/xunit/2.9.3); [xunit.runner.visualstudio `3.0.0`](https://www.nuget.org/packages/xunit.runner.visualstudio/3.0.0) | Apache-2.0 |

**Backend update (2026-12-10).** The API directly references
[`Microsoft.Bcl.Cryptography@10.0.16`](https://www.nuget.org/packages/Microsoft.Bcl.Cryptography/10.0.16)
to replace the vulnerable `10.0.2` version pulled in by IdentityModel
([GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)).
The patched package is [MIT-licensed at its source revision](https://github.com/dotnet/dotnet/blob/70751fcf866e05a69b085a8d9e233b5da81aef80/src/runtime/LICENSE.TXT).
The [backend Dockerfile](backend/Dockerfile) also pins the Microsoft ASP.NET
Core/.NET `10.0.16` runtime image; the SDK and license terms are unchanged.

**Transitive NuGet.** A fresh restore using the configured feed resolved 46
transitive packages for the API and 77 for the test project. Across both
graphs, 95 distinct package/version pairs were transitive in at least one
project. Their exact package archives or upstream sources support the
following classification:

| License or terms | Transitive package versions | Evidence |
|---|---:|---|
| MIT | 87 | Exact `.nuspec` license expressions in the restored archives. |
| Apache-2.0 | 6 | Five exact `.nuspec` expressions and test-only [`xunit.abstractions@2.0.3`](https://www.nuget.org/packages/xunit.abstractions/2.0.3). Its older metadata links to a mutable license URL; upstream [added the Apache-2.0 notice without changing the tagged source](https://github.com/xunit/abstractions.xunit/compare/489a2b3949a9ae8587201a22a8ecfc1d791fa1f3...f62f6907f7a209865fe9cbbd99612c0a28fe4bf5) before NuGet publication. |
| Microsoft product terms | 2 | [`Microsoft.Data.SqlClient.SNI.runtime@6.0.2`](https://www.nuget.org/packages/Microsoft.Data.SqlClient.SNI.runtime/6.0.2) and [`Microsoft.Identity.Client.NativeInterop@0.20.6`](https://www.nuget.org/packages/Microsoft.Identity.Client.NativeInterop/0.20.6). Both ship license files and come through the EF Core SQL Server provider and `Microsoft.Data.SqlClient`; NativeInterop is reached via `Microsoft.Identity.Client.Broker`. They qualify under ARC-10's Microsoft-product allowance, not as OSI-licensed packages. |

This records the graph resolved on 2026-12-08. NuGet transitive versions
are not pinned by a checked-in lockfile, and restore does not prove which
assets ship in a released image or that all redistribution notices ship.

**Transitive npm data.** Screening all 583 npm lockfile entries against
the [SPDX license list's OSI flags](https://spdx.org/licenses/) identified
three transitive data packages without an OSI-approved license option.
Both branches have the same parent paths; none is pulled in by React.

| Data package and terms | Immediate parent | Direct dependency path |
|---|---|---|
| [`caniuse-lite@1.0.30001828`](https://www.npmjs.com/package/caniuse-lite/v/1.0.30001828), CC-BY-4.0 | `next` and `browserslist` | `next` directly; also `eslint-config-next` → `eslint-plugin-react-hooks` → `@babel/core` → `@babel/helper-compilation-targets` → `browserslist` |
| [`language-subtag-registry@0.3.23`](https://www.npmjs.com/package/language-subtag-registry/v/0.3.23), CC0-1.0 | `language-tags` | `eslint-config-next` → `eslint-plugin-jsx-a11y` → `language-tags` (development only) |
| [`mdn-data@2.27.1`](https://www.npmjs.com/package/mdn-data/v/2.27.1), CC0-1.0 | `css-tree` | `jsdom` → `@asamuzakjp/dom-selector` → `css-tree`; Vitest also reaches it through jsdom (development only) |

The [team decision to retain the two Next.js data dependencies](docs/dependency-vetting.md#team-decision-nextjs-transitive-data)
does not establish a jury-approved exception or cover `mdn-data`. Confirm
ARC-10's treatment of these datasets before claiming compliance.
`type-fest@4.41.0` offers MIT as an alternative to CC0. Do not assume that a
lockfile entry ships in a release image.
The registry also marks the locked `eslint@9.39.5` unsupported; that's a
maintenance follow-up, not a license mismatch. Released-image component
and notice verification remain outstanding.

### Tests

For QA-02's revision-pinned verification report and required human keyboard/
screen-reader evidence, see the [verification runner and checklist](docs/testing/qa-02-verification.md).
Missing manual or Preview/Release image evidence remains pending and makes the
runner exit unsuccessfully; automated accessibility checks do not replace it.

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
npm run lint
npm run format:check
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
configuration, API cookie/CSRF/query forwarding, health proxying, failed-backend
responses, and path/target confinement. These use synthetic data and mocked
identity/API responses; they are not real-tenant browser end-to-end evidence.
The earlier CRA lockfile required CFS-visible transitive versions. The merged
Next.js lockfile is validated separately; installs must continue using the
configured feed.

The backend CI job checks whitespace formatting for changed C# files in
`backend` and `backend.Tests`. It does not reformat untouched legacy files.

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
authentication uses server-side Entra OpenID Connect and cookie sessions;
local-cookie integration tests use the actual cookie/password/CSRF pipeline,
not the test principal handler.
CI runs the same domain, HTTP
authorization, database, concurrency, and API workflow tests.

Backend verification for [BE-C11 (#107)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/107):

| What to verify | Representative tests |
| --- | --- |
| Work-order transitions, allocation and rent rounding, and half-open lease overlap | [DomainTests](backend.Tests/DomainTests.cs); the lease tests exercise the same predicate used by the SQL query. |
| HTTP endpoints, persisted data, safe error contracts, and cache invalidation after commit | [ApiTests](backend.Tests/ApiTests.cs) against disposable SQL Server. |
| Transaction ownership, rollback, and concurrent lease writes | [TransactionTests](backend.Tests/TransactionTests.cs) and [LeaseIntegrityTests](backend.Tests/LeaseIntegrityTests.cs) against disposable SQL Server. |
| Role and resource authorization | [PermissionTests](backend.Tests/PermissionTests.cs), included in the unfiltered [backend CI job](.github/workflows/ci.yml). |

For a focused check of the domain rules and SQL lease behavior:

```powershell
.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~DomainTests|FullyQualifiedName~LeaseIntegrity'
```

Run the unfiltered command above for full verification, including the
permission matrix. The focused run does not replace it.

The suite also validates the real OpenID Connect code flow using a local fake
token endpoint and synthetic signing keys (no real Entra sign-in), including
invalid signatures, issuer/audience/tenant/nonce/expiry, missing identities,
disabled/unrecognized accounts, token-free cookies, CSRF, and logout revocation.
Deterministic clock tests check the exact idle and absolute boundaries.
The suite also performs SQL backup, checksum verification,
restore into a separately named disposable database, and restored-data/trigger
checks. Backup files live only in the temporary SQL container.

The original 34-test pass and packaged startup checks ran against Docker Desktop
before the Rancher-only requirement was clarified; those historical results are
not Rancher acceptance evidence. An earlier **39-test backend suite passed on
Rancher Desktop on 2026-11-30**, including real SQL concurrency, backup/restore,
technician-directory/role-list authorization, billing-preview consistency, and
local password/cookie/CSRF/lockout/disabled-account protection. Local mode is also
verified to reject Production; Entra mode rejects local password sign-in while
retaining the shared session and CSRF endpoints.
Results are retained under `artifacts/tests`. Initial CFS package-download TLS
errors recovered through NuGet retries without a feed bypass or cache workaround.
That local-mode deployment and live HTTP sign-in check also passed.
Current HTTPS/browser evidence is recorded below; real-tenant Entra acceptance
remains separate.
The local runner refuses Docker Desktop; GitHub Actions uses its headless Linux
engine, not Docker Desktop.

### Complete permission-workflow validation (2026-12-02)

| Check | Result |
|---|---|
| `.\scripts\Test-Backend.ps1 -KeepResults` | 82 tests passed against isolated SQL Server, including role/building boundaries, local account invitations, versioned lifecycle edits, immutable billing history, meter retirement, announcement withdrawal, and current-resident repair choices |
| `npm run typecheck` in `frontend` | Passed |
| `npm test -- --watchAll=false --runInBand` in `frontend` | 39 tests passed |
| `npm run test:server` in `frontend` | 3 tests passed |
| `npm run build` in `frontend` with `CI=true` | Passed, including linting |
| `artifacts\dotnet-sdk\dotnet.exe format backend\backend.csproj --no-restore --verify-no-changes --include <changed backend files>` and equivalent scoped check for `backend.Tests\backend.Tests.csproj` | Passed |
| `.\scripts\Deploy-Rancher.ps1` without seed/bootstrap | Passed: website, API, and SQL healthy over trusted local HTTPS; meter-retirement migration applied; all eight immutable SQL triggers enabled |
| Pre/post-deployment database comparison | Accounts, password hashes, role assignments, and people preserved exactly; five accounts and credentials, two global administrator assignments, zero buildings, zero work orders |
| Live HTTPS sign-in/profile/sign-out smoke checks | Passed for all four `test<rolename>` users with their existing passwords; HttpOnly/Secure/SameSite=Strict cookies verified, and signed-out requests rejected |
| Authenticated deployed API inspection | New lifecycle/account endpoints present; administrator's account list includes friendly usernames; building list remains empty |

Use **Test every permission after an operational reset** above to create a test
building and restore building-scoped test assignments through the UI. Deployment
does not recreate operational fixtures. Payments remain simulated, email is not
sent, and real-tenant Microsoft sign-in still requires external configuration.

### Authentication and account-management validation (2026-12-01)

| Check | Result |
|---|---|
| `.\scripts\Test-Backend.ps1 -KeepResults` | 70 tests passed against isolated SQL Server, including exact idle/absolute expiration boundaries, logout replay, account disable/re-enable, role retention, concurrency, and offline Microsoft code-flow validation |
| `npm run typecheck` in `frontend` | Passed |
| `npm test -- --watchAll=false --runInBand` in `frontend` | 34 tests passed |
| `npm run test:server` in `frontend` | 3 tests passed |
| `npm run build` in `frontend` with `CI=true` | Passed, including linting |
| Scoped `dotnet format` verification of changed authentication/account-management code and tests | Passed |
| Local Rancher HTTPS deployment and `.\scripts\Test-LocalApplication.ps1 -Credential $credential` | Passed: trusted HTTPS, secure cookie flags, expiration deadline, CSRF, protected workflows, and logout cookie-replay rejection; SQL data retained and Data Protection keys mounted in a persistent volume |
| Isolated headless Edge local-mode acceptance | Passed: list-only users, Grant Role, current assignments, hidden IDs, self-disable protection, disable/re-enable, permanently revoked old session, fresh sign-in, HttpOnly/Secure/Strict cookies, and empty localStorage/sessionStorage; test technician left enabled |
| Internal plaintext authentication request | Rejected with HTTP 400; internal health checks remain available |
| Real-tenant Microsoft sign-in | Not run: a confidential Web registration and server-side client secret are not configured; offline protocol tests do not replace this acceptance |

That 2026-12-01 verification used the then-current HTTPS website configuration.
Current Rancher verification uses **http://localhost:8090** on both local
hops without certificate setup. Secure session-cookie attributes are unchanged.

### Earlier role-matrix validation (2026-12-01)

| Check | Result |
|---|---|
| `.\scripts\Test-Backend.ps1 -KeepResults` | 65 tests passed against isolated SQL Server, including migrations, four-role boundaries, building scope, local role-test fixtures, role edit/save/concurrency guards, named occupancy lookups, and existing workflows |
| `npm run typecheck` in `frontend` | Passed |
| `npm test -- --watchAll=false --runInBand` in `frontend` | 28 tests passed |
| `npm run build` in `frontend` with `CI=true` | Passed, including linting |
| Local Rancher deployment and `.\scripts\Test-LocalApplication.ps1 -Credential $credential` | Passed with `testadministrator`: healthy app/SQL, assets, sign-in, four properties, map, dashboard, OpenAPI, CSRF, logout; existing SQL volume preserved |
| Isolated headless Edge local-administrator workflow | Passed: select named user, view assignment, edit/save, full-reload persistence, friendly labels, original test role restored |
| Multi-user Entra browser acceptance | Not run; Entra registrations remain unconfigured |

### Previous local validation (2026-11-30)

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
   and change status to Assigned. As technician, start, hold, resume, resolve
   it, and add a private note. As resident, confirm the note is absent, reopen,
   then close after the technician resolves again. Verify administrator and
   manager execution/confirmation controls are absent and their direct writes
   are denied.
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
| Dashboards, CSV, append-only audit | Dashboards and Communications modules; scoped projection, SQL trigger, and authorization tests |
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

## Frontend foundation

The [frontend baseline ADR](docs/adr/006-nextjs-frontend.md) documents the
**Next.js App Router** foundation used by the web app. The
[FE-C01 spec](docs/specs/fe-c01-frontend-foundation.md) records the behavior-parity
and deployment checks required for promotion; implementation does not by itself
establish that every acceptance check has passed.

