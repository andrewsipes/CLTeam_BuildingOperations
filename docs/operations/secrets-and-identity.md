# Secrets and workload identity

This guide covers [OPS-C06 (#121)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/121)
and [SEC-08 (#212)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/212).
Use the [rotation and exposure-response runbook](secret-rotation.md) for
issuer-side changes, revocation, consumer cutover, verification and recovery.
Creating a DPAPI store or editing deployment configuration is not password rotation.
The runbook stages a candidate from the confirmed project's active DPAPI store
without requiring the operator to recover or re-enter unaffected passwords.

## Scan before committing

Install Gitleaks from the [official v8.30.1 release](https://github.com/gitleaks/gitleaks/releases/tag/v8.30.1),
verify the archive against its published checksum, and put the executable on
`PATH`. That is the same version used by PR CI. From the repository root, on
Windows in PowerShell or in Bash:

```text
gitleaks version
git config --local core.hooksPath .githooks
git config --show-origin --get core.hooksPath
```

If the checkout already uses a different hook path, retain its existing checks
and integrate the repository hook before switching. The
[pre-commit hook](../../.githooks/pre-commit) scans staged changes, redacts
findings, and blocks the commit if Gitleaks is missing or reports a finding.
[PR CI](../../.github/workflows/ci.yml) scans Git history independently on PRs
to `preview` and `main`; the local hook does not replace it. Keep GitHub push
protection enabled where the repository owner has it available.

If a real credential made it into Git, revoke or rotate it and notify the
repository owner. Deleting it in a later commit does not remove it from
history. Do not paste the value into a PR, issue, or build log.

## Where configuration belongs

| What | Where to keep it |
| --- | --- |
| Local SQL administrator, application, demo and local-admin passwords | Prefer the Windows CurrentUser DPAPI store below. An ignored `.env` remains a compatibility path, not encrypted storage. Commit only names/placeholders in [the template](../../.env.example). |
| Local Entra client secret, if required | An approved workstation secret store or private, ignored `.env`. The four-password DPAPI helper does not manage Entra secrets. |
| GitHub Actions client, tenant, and subscription IDs for ACR | Configuration variables on the matching GitHub environment. These are identifiers, not credentials. |
| Credentials explicitly required by a future CI job | GitHub Actions **environment secrets**, scoped to the job's environment. Do not put credentials in repository/environment variables or pass them as Docker build arguments. |
| Hosted application secrets, if hosting is added | Azure Key Vault or the team's approved runtime secret store. Inject secrets at runtime, not into an image. |

DB-C04 mounts `MSSQL_APP_PASSWORD` and `DEMO_PASSWORD` as separate Compose
secrets. The API does not receive `MSSQL_SA_PASSWORD`; only SQL and the one-shot
initializer use it. Environment-backed Compose mounts do not encrypt the source
`.env` file and are not a hosted secret store. See the
[initialization/identity boundaries](../architecture/migrations-and-seed.md#application-identity-and-secrets).

## Encrypted Windows credentials

Use PowerShell 7.5+. [Initialize-LocalSecrets.ps1](../../scripts/Initialize-LocalSecrets.ps1)
encrypts the four local passwords with Windows **CurrentUser DPAPI**, binds the
payload to the Compose project name, and creates an owner-only file ACL. The
default file is `%LOCALAPPDATA%\BuildingOperations\Secrets\<ProjectName>\credentials.dpapi.json`,
outside the checkout. No external package, cloud subscription, or additional
Windows service is required.

Choose **one** initialization route:

```powershell
# Existing credentials: enter the exact retained passwords through hidden prompts.
.\scripts\Initialize-LocalSecrets.ps1

# Existing .env: preserve its passwords, verify encrypted round-trip, then clear
# only MSSQL_SA_PASSWORD, MSSQL_APP_PASSWORD, DEMO_PASSWORD, LOCAL_ADMIN_PASSWORD.
.\scripts\Initialize-LocalSecrets.ps1 -ImportDotEnv

# Fresh, uninitialized database only: generate strong random credentials.
.\scripts\Initialize-LocalSecrets.ps1 -Generate
```

Import uses Compose's parser; Docker CLI/Compose must be installed, but this
operation does not start containers. Missing values fail without changing `.env`.
Use `-ImportDotEnv -GenerateMissing` only when each missing credential belongs
to an identity that has **not** been provisioned. Do not generate a replacement
for a retained SQL volume, application login, administrator, or seeded account.
Interactive initialization is useful when you want to choose a known demo-login
password. Generated passwords are never printed.

Then start and seed using the encrypted source:

```powershell
.\scripts\Deploy-Rancher.ps1 -RequireLocalSecrets -Seed
```

The launcher automatically uses an existing store for its project. Explicit
`-SecretStorePath` also requires the specified file. Missing required stores,
corrupt payloads, wrong-project payloads, or decryption errors stop startup;
they never fall back to plaintext credentials. Without an existing store and
without either requirement option, legacy private configuration still works.
Pass the same `-ProjectName` to initialization and deployment for custom projects.

Decryption happens only for the launcher operation. Child Compose processes
inherit the passwords, and the previous process environment is restored on
success or failure, including restoring **absent**, not just empty, variables.
Compose still mounts the application/demo passwords at runtime; the API does not
receive the SQL administrator password. Running `docker compose` directly, the
Bash launcher, and separate scenario scripts do **not** automatically decrypt
the Windows store. For the browser scenarios on an authorized,
freshly seeded disposable project, scope decryption and use that project's
seed reference date and loopback origin:

```powershell
Import-Module .\scripts\LocalSecrets.psm1
Invoke-WithLocalSecretStore -Path (Get-LocalSecretStorePath) `
    -ProjectName clteam-building-operations -Required -Operation {
    .\scripts\Test-SignatureScenarios.ps1 -BaseUrl http://localhost:8090
}
```

This protects secrets **at rest**, not against a compromised Windows account,
an administrator inspecting running processes/containers, or command tracing.
Do not print the decrypted dictionary, run configuration dumps, or enable
PowerShell transcription/debug tracing around secret operations. Keep an
approved recoverable copy of the exact passwords: do not assume the encrypted
file can be transferred to another machine/account or recovered after loss of
the Windows profile. Existing stores are never overwritten, and initialization
does not rotate any database/account password. If import cleanup fails, the
verified encrypted copy remains; resolve the reported file-write error and
remove the original plaintext assignments securely. Never delete the SQL volume
as a credential-recovery shortcut. Hosted deployments still need their own
approved secret store or managed identity.

Run `.\scripts\Test-LocalSecrets.ps1` for the real Windows DPAPI, ACL, import,
tamper/project rejection, missing-value, and launcher environment-cleanup tests.
The tests use disposable fixtures only, not the developer's `.env`, store, SQL
volume, or running stack. The Windows CI job runs them too and gates the existing
required backend check.

## ACR publication

The [Preview publishing job](../../.github/workflows/publish-images.yml)
requests a short-lived Azure token using GitHub OIDC. It uses
`acr-preview`, restricted to `preview`, and an identity granted `AcrPush`
on the registry only. See the [setup instructions](../rancher-startup.md#one-time-ci-setup)
for the exact subject. No client secret or ACR admin password is needed.

Do not reuse the Preview identity for Release. Before enabling Release,
verify its separate identity and `acr-release` rules: authorized version
tags only, a required reviewer, and no self-approval. Verify each environment
with a successful Azure Login step in its own publishing run.

## Hosted SQL connectivity check

The [publish workflow](../../.github/workflows/publish-images.yml) can run the
SQL probe in a separate job after publishing and verifying the images. The
probe reads schema metadata and EF migration IDs only; it does not migrate,
seed, or read application rows. PR CI still uses disposable SQL.

Before enabling it:

- Reuse `acr-preview` for the `preview` branch and `acr-release` for validated
  Release tags. Keep required reviewers and prevent self-review in `acr-release`.
  The probe shares its publishing environment's approval boundary: another
  workflow authorized to use that environment can request a token for the
  same OIDC subject. A separate job and identity do not change that boundary.
- Add `SQL_AZURE_CLIENT_ID`, `SQL_RESOURCE_GROUP`, `SQL_SERVER`, and
  `SQL_DATABASE` to each environment. Reuse its existing `AZURE_TENANT_ID` and
  `AZURE_SUBSCRIPTION_ID`. Bind a separate Entra identity per target to
  `repo:andrewsipes/CLTeam_BuildingOperations:environment:acr-preview` or
  `repo:andrewsipes/CLTeam_BuildingOperations:environment:acr-release` with
  audience `api://AzureADTokenExchange`. Do not reuse the ACR publisher or API identity.

  | Variable or setting | Preview | Production |
  | --- | --- | --- |
  | GitHub environment | `acr-preview` | `acr-release` |
  | Probe identity | `clteam-preview-sql-probe` | `clteam-prod-sql-probe` |
  | `SQL_RESOURCE_GROUP` | `CLTeam_BuildingOperations-rg` | `CLTeam_BuildingOperations-rg` |
  | `SQL_SERVER` | `cltteam-building-operations-sql-server` | `cltteam-building-operations-sql-server` |
  | `SQL_DATABASE` | `cltteam-building-operations-sql` | `cltteam-building-operations-sql` |
  | Repository enable flag | `ENABLE_PREVIEW_SQL_PROBE` | `ENABLE_PRODUCTION_SQL_PROBE` |

- For the [shared hosting configuration](app-service-delivery.md), grant
  both probe identities these Azure management operations only at the
  retained logical server scope:
  server read, Entra-only setting read
  (`Microsoft.Sql/servers/azureADOnlyAuthentications/read`), and
  `Microsoft.Sql/servers/firewallRules/read`, `/write`, and `/delete` (all
  under the same `Microsoft.Sql/servers/firewallRules` prefix).
  Firewall write can change any rule at this scope; the workflow's `/32`
  restriction is not an Azure RBAC constraint. Keep this identity off PR jobs.
- An authorized SQL administrator must separately create the identity's
  contained user in the matching database. For this read-only probe it needs `CONNECT`,
  `VIEW DEFINITION` on the database to distinguish hidden metadata from absent
  objects, and `SELECT` on `dbo.__EFMigrationsHistory` if that table exists.
  Do not grant data reader, schema changes, or owner privileges. Azure RBAC
  and GitHub OIDC do not grant SQL database access.
- After the workflow is merged and the target's network path and grants are
  approved, set its **repository Actions variable** to `true`. Leave the
  Production flag unset until the Preview probe succeeds. Setting a flag does
  not trigger a run; the next successful publication for that target runs
  the probe. Do not create a Release tag just to test the probe.

The runner queries `https://api.ipify.org` over HTTPS and trusts it to report
the runner's public IPv4 accurately. The global-address check does not prove
ownership: an incorrect response could allow a different host to reach the
SQL endpoint, but that host would still need Entra authentication and DB
grants. The workflow adds a server rule for that one IP, then asks SQL to
accept an Entra token over an encrypted, certificate-validated connection.
It never uses the shared GitHub Actions CIDRs. If HTTPS and SQL traffic leave
the runner through different IPs, the probe fails rather than broadening the
rule. If firewall denials persist, the probe allows a full five minutes for
propagation before its final attempt. Identity, TLS, and query errors aren't
retried. The token file is private to the runner UID, ephemeral, and not a
workflow artifact.

The workflow serializes and queues runs per target and removes the current
rule even after ordinary failure or cancellation. A hard runner loss can
leave a rule behind; Azure SQL firewall rules don't expire. The next
approved run prunes stale rules matching
`gha-preview-probe-<run-id>-<attempt>` or `gha-release-probe-<run-id>-<attempt>`
for its own target and the single-IP shape, before eligibility or IP discovery
checks. If no retry is planned, an operator should remove that exact stale
rule in Azure Portal after confirming its run isn't active. Reserve this
prefix for the workflow only.
