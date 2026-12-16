# Secret rotation and exposure response (SEC-08)

Applies to [SEC-08 #212](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/212).
Read the [storage and identity guide](secrets-and-identity.md) first.
This procedure changes no live credential by itself. Rotation, revocation,
consumer restarts and removal of old stores require the authorized operator's
approval for the exact identity, environment and affected consumers.

## 1. Scope and ownership

| Material | Authority / consumers | Rotation owner and important constraint |
| --- | --- | --- |
| `MSSQL_APP_PASSWORD` | SQL login `buildingops_app`; mounted application-password input in API and initializer | Database + application operator. The initializer creates a missing login and verifies its supplied password; it **does not reset an existing login**. |
| `MSSQL_SA_PASSWORD` | SQL administrator; SQL health check and one-shot initializer, not the normal API | Database operator. Changing Compose configuration or a DPAPI file does not change the retained database's login password. Keep a working independent administrative recovery path. |
| `ENTRA_WEB_CLIENT_SECRET` / `Entra:ClientSecret` | Entra app credential used by server-side code exchange | Authorized Entra application owner + runtime operator. Not stored by the four-password local DPAPI helper and never delivered through public frontend configuration. |
| `LOCAL_ADMIN_PASSWORD` / `DEMO_PASSWORD` | Initial local provisioning / explicit synthetic seeding; existing accounts store salted hashes | Application operator, Development/Testing only. Changing these inputs or rerunning bootstrap/seed **does not reset existing account passwords**. They are not a production authentication mechanism. |
| Data Protection key files | ASP.NET cookie-ticket encryption/validation; persistent `operations-keys` volume | Identity/runtime operator. Routine key rollover is different from compromise recovery; removing an old key alone may leave running processes with cached material and existing SQL sessions. |
| Publication identity / accidental PAT, registry or cloud credential | GitHub-to-Azure publication uses short-lived OIDC, not an app secret | Repository + cloud identity owner. Revoke a leaked static credential at its actual issuer. For OIDC compromise, disable the affected trust/identity and review grants; changing an unrelated app secret is not recovery. |

Keep the non-secret rotation record with identity name, environment, operator,
approval, incident/change reference, UTC times, consumer list, verification
results and new secret **version identifier**, never its value or a token/hash.
Record any temporary downtime and rollback decision. Do not invent an operator
approval, rotation timestamp or completed step.

## 2. Exposure: contain and revoke first

1. Treat a scanner finding as sensitive. Do not paste the value, raw report,
   authorization header, private key, connection string or decrypted store into
   chat, an issue, screenshots or logs. Record only the affected identity,
   redacted finding/rule, path, revision/image digest and restricted evidence
   location. If a value is already exposed, do not copy it to another report.
2. Notify the repository/service owner immediately. Identify every affected
   environment and consumer from non-secret configuration and approved inventory.
   Do not assume a dev-named identity has no other consumers.
3. The authorized owner must **revoke/disable the exposed credential immediately**.
   Stop or isolate dependent entry points when needed. Do not wait for a PR,
   history rewrite, weekly release or replacement rollout to make the leaked
   credential invalid. If access or approval is unavailable, escalate to that
   owner/on-call and report that revocation is pending; do not report containment.
4. Revoke affected application/provider sessions or SQL connections as appropriate
   to the exposure. Password changes alone do not necessarily terminate an
   already authenticated session or pooled connection.
5. Issue a replacement through the trusted issuer and follow the relevant section
   below. For an exposed credential, never retain a planned overlap window or
   roll back to the compromised value to restore availability.
6. Preserve restricted forensic evidence and review access/audit records over the
   exposure window. A clean scan after removing a file does not prove the old
   credential was never used. Follow incident escalation if misuse is suspected.

No exposure is asserted by this runbook. Do not rotate live values merely to
produce evidence for the issue.

## 3. Common preparation for a planned rotation

1. Confirm the exact project, login/application, database/tenant, retained
   volumes, active image/config revision, secret authority and consumers.
   Agree the maintenance window and an independent recovery identity.
2. Check a current recoverable database/key backup and access to the authorized
   administrative channel. Do not test by deleting or replacing retained volumes.
3. Obtain the replacement through the approved secret manager or hidden input.
   Never use a literal password in shell history, SQL text saved to disk, source,
   Docker `ARG`/image `ENV`, terminal screenshots or logs. Disable transcription,
   verbose SQL/HTTP logging and debug traces for credential operations.
4. Prepare the replacement runtime source without exposing it. Keep unrelated
   secret values unchanged; validate the secret manager's version/access controls.
   Do not put an app secret into ordinary configuration variables or public
   `/config.json`.
5. Plan how to force **new authentication**, not reuse a pool/session, for both
   positive verification of the replacement and negative verification of the old
   credential. Only declare success after both checks and consumer smoke tests.

### Versioned Windows DPAPI replacement

The existing writer intentionally refuses to overwrite an existing store.
Use the **existing project name and active store path confirmed in preparation**,
including any custom `-ProjectName` or `-SecretStorePath`. Do not substitute the
default project. Run as the Windows user who owns the store. Read the encrypted
store privately, replace just one credential, and verify a new candidate;
operators do not need to retrieve or re-enter the other stored passwords.
Do not use `-Generate` for an existing database or `-ImportDotEnv` to rotate a password.

```powershell
Import-Module .\scripts\LocalSecrets.psm1
$project = Read-Host 'Confirmed existing Compose project name'
if ($project -cnotmatch '^[a-z0-9][a-z0-9_-]*$') { throw 'Enter the confirmed existing project name.' }
$candidateStore = & {
    $activeStore = Read-Host 'Confirmed absolute path to the active DPAPI store'
    if (![IO.Path]::IsPathFullyQualified($activeStore)) { throw 'An absolute active store path is required.' }
    $name = Read-Host 'Credential name to replace'
    if ($name -cnotin @('MSSQL_SA_PASSWORD', 'MSSQL_APP_PASSWORD', 'DEMO_PASSWORD', 'LOCAL_ADMIN_PASSWORD')) {
        throw 'Select exactly one supported credential name.'
    }
    $values = Read-LocalSecretStore -Path $activeStore -ProjectName $project
    $replacement = Read-Host "Approved replacement for $name" -AsSecureString
    try { $values[$name] = [Net.NetworkCredential]::new('', $replacement).Password }
    finally { $replacement.Dispose() }
    $path = Join-Path ([IO.Path]::GetDirectoryName($activeStore)) (
        'credentials-rotation-{0}.dpapi.json' -f [Guid]::NewGuid().ToString('N')
    )
    Write-LocalSecretStore -Path $path -ProjectName $project -Secrets $values
    $verified = Read-LocalSecretStore -Path $path -ProjectName $project
    foreach ($key in $values.Keys) {
        if ($verified[$key] -cne $values[$key]) { throw 'DPAPI candidate verification failed; stop rotation.' }
    }
    $path
}
```

Only the verified candidate path leaves the block, not the four values. The
active store remains unchanged. This **does not change** SQL/account passwords. Complete the
issuer-side change before restarting consumers with the candidate:

Before running `migrate` for rotation, have the database owner independently
confirm the intended SQL instance, the existing `BuildingOperations` database,
and that its applied EF migration history matches the approved initializer
image with no pending migrations. Stop if the database is missing, a
migration is pending, or the state cannot be verified; handle schema changes
through the [separate migration procedure](../architecture/migrations-and-seed.md).
The initializer runs `--migrate` before provisioning/checking the application
login. It can create a missing database or apply schema changes; it is not a
read-only credential probe.

Use the already approved image pair and Compose mode; changing an environment-
backed secret alone does not reliably cause Compose to recreate an unchanged
container. From the repository root, run a fresh initializer and **explicitly
recreate** the backend inside the candidate-store scope. If the login was
disabled during containment, the database owner must first re-enable it as
described in section 4, after replacing the compromised password.

```powershell
$composeFiles = @('-f', 'docker-compose.yaml')
# For an existing published-image installation, also use its approved override
# and retain its existing RELEASE_IMAGE_PREFIX and RELEASE_TAG:
# $composeFiles += @('-f', 'docker-compose.release.yaml')
```

For administrator rotation, run the image preflight in section 4 before the
authority change and recreate SQL before running the initializer/backend block.

```powershell
Invoke-WithLocalSecretStore -Path $candidateStore -ProjectName $project -Required -Operation {
    & docker compose --project-name $project @composeFiles run --rm --no-deps --pull never migrate
    if ($LASTEXITCODE -ne 0) { throw 'Rotation initializer verification failed; keep consumers quiesced.' }
    & docker compose --project-name $project @composeFiles up --detach --force-recreate `
        --no-deps --no-build --pull never --wait --wait-timeout 180 backend
    if ($LASTEXITCODE -ne 0) { throw 'Rotated backend did not become ready; do not report rotation success.' }
}
```

Run this only in the approved maintenance window with the intended images
already available locally; it does not select a new version, build images or
seed demo data. `run --rm` creates a fresh one-shot initializer using the
replacement input rather than reusing a previously completed container.
No volumes are removed. A SQL-administrator rotation additionally requires the
SQL health-check consumer recreation below. After verification, update the operator's
approved launch configuration to require the new path for **all future launches**.
The default canonical store is still the old one; do not silently fall back to
it. Retire the obsolete encrypted store through approved cleanup once recovery
policy permits. If standardizing on the canonical path, its controlled
replacement must preserve owner-only ACLs and be verified before default launch;
the helper provides no in-place overwrite/promotion command.

For hosted secrets, use the platform secret manager's new version/reference and
approved rollout instead; DPAPI is workstation-specific, not a hosted vault.

## 4. SQL login passwords

Use the database administrator's approved, secret-aware administrative client;
the authority change is SQL Server `ALTER LOGIN` for the **exact named login**.
Do not pass a password through `sqlcmd -P`, embed it in an `-Q` string, interpolate
it into saved SQL, print an exception containing it, or execute a command copied
from an untrusted source. Validate the new password against SQL policy first.
Where a client builds the command, it must handle the password as a protected
input, escape it correctly and suppress value/command logging.

### Application SQL login

1. Quiesce the API/worker and other consumers during the approved window; preserve
   SQL volumes, keys and data. For an exposure, disable the login and terminate
   its existing sessions immediately under database-owner control.
2. Connect using the independent migration/database administrator, verify the
   target instance/database and change `buildingops_app` at the SQL authority.
   Do not call provisioning as a password-reset API. Do not grant `sysadmin`,
   `db_owner` or schema permissions to get around a failed change.
3. Update the mounted application-password source/DPAPI candidate. If the login
   was disabled for containment, the database owner must authorize
   `ALTER LOGIN [buildingops_app] ENABLE` **after** the password/source replacement
   and before new connection checks or consumer startup. The old password must
   remain invalid, and terminated old sessions must not be resumed. Then run the
   fresh initializer and force-recreate the backend using section 3, so it reads
   new material and discards old pools. These are approved operator actions, not
   automatic effects of this documentation.
4. Open a new connection using the replacement, with pooling disabled for the
   credential check. Confirm the intended database/login, normal authorized
   application reads/writes, and unchanged denial of DDL/migration-history edits.
   Open a separate **new** connection with the old password and require failure.
5. Check initializer success and `/health/ready` from the intended origin, an
   authorized application read/write and a denied cross-scope action. Inspect
   sanitized error/audit records. Do not run destructive smoke tests against
   customer or retained business data.

### SQL administrator

Use a second authorized administrator/recovery channel so losing the old
administrator connection cannot lock out recovery. Before changing the login,
validate the replacement against both SQL's password policy and the consumer
configuration. Compose inserts `MSSQL_SA_PASSWORD` unquoted into the
initializer's SQL connection string. Generate a long random replacement in
the approved password manager using ASCII letters, digits and `!_@-` only,
meeting the organization's complexity and length requirements. Do not use
semicolons, quotes, whitespace or control characters in this Compose input.
Before changing the exact SQL login at the authority, establish that the image
resolved by the approved Compose configuration is the **same immutable image**
as the existing running SQL container. `--pull never` alone can still use a
different locally tagged `2022-latest`. Keep the retained SQL container running
for this check and do not pull, retag or rebuild images during the window.
After the authority change, update the SQL health-check/initializer secret
sources and recreate only the approved consumers. The normal API must still use the limited
application login, not the rotated administrator credential. With a retained SQL
volume, changing `MSSQL_SA_PASSWORD` in Compose is **not** the password change.
Verify new/old fresh connections separately, readiness, initialization access
and unchanged runtime least privilege. Never delete a SQL volume to "apply" a
new password.

For the preflight and recreation, use the same approved `$composeFiles` and
candidate-store scope from section 3. After recreating SQL, run that section's
fresh initializer and backend recreation.
The SQL health check passes the administrator password via `SQLCMDPASSWORD`,
not in the `sqlcmd` arguments. Use this checkout's Compose definition, not an
older copy that uses `-P`:

```powershell
function Assert-RotationSqlImage {
    $container = @(& docker compose --project-name $project @composeFiles ps --status running --quiet sql)
    if ($LASTEXITCODE -ne 0 -or $container.Count -ne 1 -or !$container[0]) {
        throw 'Cannot identify exactly one running SQL container for this project.'
    }
    $running = & docker container inspect --format '{{.Image}}' $container[0]
    if ($LASTEXITCODE -ne 0 -or !$running) { throw 'Cannot identify the running SQL image.' }
    $reference = @(& docker compose --project-name $project @composeFiles config --images sql)
    if ($LASTEXITCODE -ne 0 -or $reference.Count -ne 1 -or !$reference[0]) {
        throw 'Cannot resolve exactly one SQL image reference from the approved Compose files.'
    }
    $local = & docker image inspect --format '{{.Id}}' $reference[0]
    if ($LASTEXITCODE -ne 0 -or !$local -or $local -cne $running) {
        throw 'The local Compose SQL image differs from the running image; stop rotation.'
    }
}

# Preflight only: run this before changing the SQL login at the authority.
Invoke-WithLocalSecretStore -Path $candidateStore -ProjectName $project -Required -Operation {
    Assert-RotationSqlImage
}
```

Stop on a mismatch. Have the deployment owner restore the approved original
image reference or handle the upgrade separately. After the authority change
and any required re-enablement, repeat the check immediately before recreation:

```powershell
Invoke-WithLocalSecretStore -Path $candidateStore -ProjectName $project -Required -Operation {
    Assert-RotationSqlImage
    & docker compose --project-name $project @composeFiles up --detach --force-recreate `
        --no-deps --no-build --pull never --wait --wait-timeout 180 sql
    if ($LASTEXITCODE -ne 0) { throw 'SQL health verification failed after administrator rotation.' }
}
```

If the exact administrator login was disabled, its independently authorized
recovery administrator must explicitly re-enable it after replacement and
before the health-check consumer authenticates. Do not re-enable the old value.

**Failure/rollback:** keep consumers quiesced if the sources and authority disagree.
Use the independent administrator to restore a consistent approved configuration
or issue another replacement; retain the database and diagnose safe metadata.
For routine planned rotation only, an explicit recovery decision may temporarily
restore the prior non-exposed credential and matching consumer source. For an
exposure, the prior value must remain invalid.

## 5. Entra server credential

1. Verify the app registration/tenant and each server consumer with its authorized
   owner. Use the approved Entra administrative surface, not frontend settings.
2. For planned rotation, create a replacement and store its value directly in the
   runtime secret manager. A brief documented overlap is allowed only when the old
   credential is not exposed and the owner approves it. For exposure, remove the
   compromised credential immediately, even if sign-in is temporarily unavailable.
3. Update only server-side `Entra:ClientSecret` / the corresponding secret reference
   and recycle affected API consumers. Do not change tenant/client IDs, redirect
   URI or role grants to make the new credential work.
4. Verify a fresh real-tenant code/PKCE sign-in through the public HTTPS origin,
   enabled-account mapping, role-scoped access, CSRF and logout/replay denial.
   Synthetic-provider tests do not establish that the credential works in Entra.
5. Remove the old credential if not already revoked, and use the issuer's approved
   verification to confirm it can no longer authenticate. Record only the old/new
   key identifiers and UTC timestamps, never the secret/token. Review affected
   sign-ins and revoke sessions if the incident scope requires it.

If replacement validation fails, do not re-enable a compromised key; use another
approved credential/recovery channel. For passwordless managed identity/OIDC,
rotate or revoke the relevant trust/grant instead of inventing a client secret.

## 6. Local account inputs and session/key compromise

- `LOCAL_ADMIN_PASSWORD` and `DEMO_PASSWORD` initialize credentials once. Existing
  hashes/lockout state are preserved on repeat runs. There is no operator password
  reset command in these launchers; do not represent seeding/provisioning as one.
- An authorized local-account recovery needs a separately reviewed application
  maintenance operation: verify the exact account, hash the replacement with the
  existing framework `PasswordHasher<LocalCredential>`, update the existing
  credential (not person/role bindings), revoke that account's SQL sessions,
  and record a safe actor/outcome audit without password/hash/session IDs. Apply
  the agreed lockout-reset policy explicitly. Do not execute an unreviewed raw
  SQL/hash-reset shortcut or create another administrator to evade recovery.
  Until that operation is approved, disable the exposed account/revoke access
  through supported administrative controls and escalate; do not claim password
  rotation completed just because a DPAPI file changed.
- For Data Protection compromise, restrict the runtime/key store, revoke affected
  SQL sessions, retire compromised material under framework/operator guidance,
  provision protected replacement material and recycle **all** consumers so cached
  old keys/tickets do not remain accepted. Confirm old cookies fail, fresh sign-in
  works and shared instances use the approved replacement key ring. Preserve
  unrelated SQL data. Routine framework key rollover is not incident recovery.

## 7. Repository, images, CI and evidence

After issuer revocation and replacement:

1. Remove the source of exposure from the current tree/build inputs. Coordinate
   any history rewrite with the repository owner and affected clones; do not
   force-push, erase audit evidence, or assume history deletion revokes a secret.
2. Run the Gitleaks history gate and the
   [all-severity image-secret gate](security-scanning.md#run-the-image-gate-locally)
   with the approved Trivy CLI on `PATH`:

   ```powershell
   .\scripts\Test-ImageSecrets.ps1 -Image @('approved-local-frontend', 'approved-local-backend')
   ```

   Replace the names with the approved existing local images. The gate rejects
   any detected secret severity, scanner errors and incomplete results; it prints
   IDs/counts only, never matched values. Filesystem **and image configuration**
   (including built-in environment values) are scanned. A valid clean report may
   omit its results array, but only a successful report bound to the inspected
   immutable image ID is accepted; malformed present arrays are rejected.
   The gate does not apply vulnerability suppression files or caller
   `TRIVY_*` settings. Its dedicated policy checks shipped Markdown, test,
   example, vendor, locale and system library files. The supplemental archive
   scan covers inherited layers and regular `node_modules` files. The
   `.gitignore` and both `.dockerignore` files exclude common local credential
   shapes; they do not detect arbitrary names/contents and are not scan substitutes.
   Build inputs are filtered **before** `COPY . .`, including intermediate layers.
   The build-context test uses synthetic fixtures and a scratch export only:

   ```powershell
   .\scripts\Test-SecretBuildContexts.ps1
   ```

3. Rebuild clean images without private files/build arguments. Scan and replace
   every affected image/tag/registry artifact under the release owner's policy;
   revoke access to compromised images/caches where appropriate. A final-stage
   clean result is not proof that a leaked builder cache was harmless.
4. Verify no private value is exposed in `/config.json`, API errors, logs,
   screenshots, Git patches, image configuration or scan artifacts. Never publish
   raw secret findings; retain only appropriately redacted evidence.
5. Record exact checked commits/image digests, scanner version/result, old-credential
   revocation and fresh-authentication outcomes, consumer readiness and recovery
   decisions. Close the incident only with the owner's explicit approval.

See the [scan policy](security-scanning.md), [controlled database initialization](../architecture/migrations-and-seed.md),
[runtime login implementation](../../backend/Shared/DatabaseInitialization.cs),
[local-secret helper](../../scripts/LocalSecrets.psm1), and
[existing credential/session tests](../../backend.Tests/LocalAuthTests.cs).
Passing these checks does not claim that every possible secret format is detectable
or that a live credential has actually been rotated.
