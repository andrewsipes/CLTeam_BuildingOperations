# Secrets and workload identity

This guide covers [OPS-C06 (#121)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/121).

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
| Local SQL administrator, application, demo and local-admin passwords, local Entra client secret | Private, ignored `.env` in the developer's checkout, or an approved workstation secret store. Commit only names/placeholders in [the template](../../.env.example). |
| GitHub Actions client, tenant, and subscription IDs for ACR | Configuration variables on the matching GitHub environment. These are identifiers, not credentials. |
| Credentials explicitly required by a future CI job | GitHub Actions **environment secrets**, scoped to the job's environment. Do not put credentials in repository/environment variables or pass them as Docker build arguments. |
| Hosted application secrets, if hosting is added | Azure Key Vault or the team's approved runtime secret store. Inject secrets at runtime, not into an image. |

## ACR publication

DB-C04 mounts `MSSQL_APP_PASSWORD` and `DEMO_PASSWORD` as separate Compose
secrets. The API does not receive `MSSQL_SA_PASSWORD`; only SQL and the one-shot
initializer use it. Environment-backed Compose mounts do not encrypt the source
`.env` file and are not a hosted secret store. See the
[initialization/identity boundaries](../architecture/migrations-and-seed.md#application-identity-and-secrets).

The [Preview publishing job](../../.github/workflows/publish-images.yml)
requests a short-lived Azure token using GitHub OIDC. It uses
`acr-preview`, restricted to `preview`, and an identity granted `AcrPush`
on the registry only. See the [setup instructions](../rancher-startup.md#one-time-ci-setup)
for the exact subject. No client secret or ACR admin password is needed.

Do not reuse the Preview identity for Release. Before enabling Release,
verify its separate identity and `acr-release` rules: authorized version
tags only, a required reviewer, and no self-approval. Verify each environment
with a successful Azure Login step in its own publishing run.
