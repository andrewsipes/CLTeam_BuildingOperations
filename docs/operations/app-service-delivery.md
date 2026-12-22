# Deploy verified images to App Service

See [OPS-C05](../specs/ops-c05-release-publishing.md) and
[proposed ADR 011](../adr/011-digest-pinned-app-service-delivery.md).
The [publish workflow](../../.github/workflows/publish-images.yml) builds,
scans, publishes, pulls and tests both images before passing their exact
verified registry digests to the deploy job.

| Target | Eligible source | Existing GitHub environment | Repository pause switch (set to `false`) |
|---|---|---|---|
| Existing main `cltteam-building-operations-api` and `cltteam-building-operations-web` sites | Current `preview` commit | `acr-preview` | `ENABLE_PREVIEW_APP_DEPLOY` |
| Same main sites | Validated `vMAJOR.MINOR.PATCH` tag on Main's first-parent history | `acr-release` | `ENABLE_PRODUCTION_APP_DEPLOY` |

This capstone budget configuration uses one shared Basic Linux plan with
no slots. Preview can replace the image pair visible on the main URL before
it is tagged as a Release. Do not use this as separate production isolation.
Both paths queue in `app-service-deploy-shared` and use only
`cltteam-building-operations-sql` on `cltteam-building-operations-sql-server`.
An older candidate whose EF migrations do not match the shared database
cannot deploy. An older candidate with a compatible schema can still
replace the pair; review that choice before approving a Release rerun.

Both paths run by default once this workflow is merged into the source
branch. Set the target's repository variable to `false` to pause future
deploy jobs. Changing a variable does not start a run or cancel one already
underway. Reuse `AZURE_TENANT_ID` and
`AZURE_SUBSCRIPTION_ID`; add `APP_DEPLOY_AZURE_CLIENT_ID` in each existing
environment only after approving deployment setup. Use a separate federated
identity per environment (same environment subject and token audience as the
existing publishing setup, including immutable GitHub IDs where required).
Do not extend the ACR publisher role. Assign only `Microsoft.Web/sites/config/read`
and `/write` at each main site scope to both deploy identities. Repoint
`SQL_SERVER` and `SQL_DATABASE` in `acr-release`, scope its SQL firewall
identity to the retained logical server, and grant its SQL probe and
migrator separate contained-user permissions on the retained database.
Do not grant SQL permissions to the App Service deploy identities.
Test the exact scopes before activation. These
permissions can write other configuration at their scope; the script limits
its own requests, not the Azure role. App Service continues to pull from ACR
using its own system-assigned identity.

| GitHub environment | Deployment identity | Assignments |
|---|---|---|
| `acr-preview` | `clteam-app-preview-deploy` | Main site for each app |
| `acr-release` | `clteam-app-release-deploy` | Main site for each app |

Restrict `acr-preview` to the Preview branch. Before merging the workflow,
verify `acr-release` independently gates deployments from eligible tags,
protect release tag creation, updates and deletion, and review bypass access.
The deployment job uses the same approval-protected environment as
publication and may require a separate approval. An environment-scoped OIDC
identity is available to workflows authorized for that environment; identity
separation is not job-level federation. Monitor the first run in each
environment. Setting up the identities does not deploy an image.

On 2026-12-16, both identity bindings, the two exact scope assignments per
identity, and both environment variables were verified. `acr-release`
requires independent review and prevents self-review, but administrator
bypass was still enabled and no active tag ruleset was visible. Resolve
these settings before the first production rollout if possible; the
maintainer deferred the changes for this setup. No pipeline deployment or
OIDC token exchange was exercised during setup.

## Rollout and recovery

For the initial move, pause both deploy paths and stop and drain application
writes, including background jobs. Keep normal traffic blocked while applying
the known-good staging pair and SQL target to the existing main sites. Bind the
main API identity to the retained SQL database with only runtime permissions;
preserve its own Entra registration and Key Vault credential. Verify main HTTPS
ingress, exact frontend origin and callback, secure CSRF, and authenticated
contact create/read-back before reopening traffic. Only then remove the staging
slots, resize the shared
plan, and recheck the actual outbound IPs against both API ingress and SQL
firewall rules. Resume the workflow only after the shared target, both
GitHub environments, and the revised workflow are verified.

1. The job signs in with the deploy identity and reads both destination
   container configurations before opening SQL access. It then checks the
   target's migration history using the verified backend digest. Pending migrations block
   rollout unless the corresponding repository variable
   `APPLY_PREVIEW_SQL_MIGRATIONS` or `APPLY_PRODUCTION_SQL_MIGRATIONS` is `true`.
   Set it only after confirming a recovery point and compatibility with the
   running image, or draining writes for an incompatible upgrade.
   `PersonContacts` requires the coordinated cutover below. Clear the
   variable after the approved run. The optional read-only SQL probe remains
   independent.
2. The job serializes both paths together and checks the triggering ref immediately
   before the SQL runner is admitted. After admission, it completes the
   matching rollout even if Preview advances, so an upgraded schema is not
   left with old images. It records the previous pair before updating both `linuxFxVersion` settings
   to digest references. It does not swap slots or change sticky SQL, Entra,
   Key Vault, proxy, identity or network configuration. Review Production
   run and tag identity again before approving a rerun of an older release.
3. Check both configured digests and wait for `/health/live` through the
   frontend to report the verified build ID in both serving container
   headers. Do not configure `DELIVERY_BUILD_ID` as an app setting: it is
   embedded in the scanned image. Then require HTTP 200 on `/sign-in` and
   `200 Healthy` on `/health/ready`. These probes sample the responding
   containers; they do not prove an authenticated session or every instance
   on a scaled-out plan. Retain the run link and separately verify Microsoft sign-in.
4. If firewall cleanup fails after successful SQL verification or migration,
   the job still attempts the matching rollout. Cleanup failure keeps the
   job red even if rollout succeeds. Verify the serving pair and remove the
   exact temporary rule; do not assume the images stayed unchanged.
   If rollout fails, set the target's switch to `false` and inspect both configured images;
   one update can succeed without the other. The run summary contains both
   prior references. Restore only a verified pair after the DB owner confirms
   backward compatibility, or fix forward with a new approved artifact.
   Never move a tag, downgrade SQL automatically, or assume a slot swap
   is available for recovery.

### Coordinated contact cutover

Use this procedure separately for Preview and Production. Do not change
contact requirements or invent defaults to make the old image writable.

1. Require a successful publish and pulled-image smoke run for the exact
   candidate pair. Compare its entire pending EF migration batch with the
   approved migration limit and grants. Rehearse that candidate with the
   scoped migrator against disposable SQL and verify recovery under
   [DB-C08 (#114)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/114).
   Do not begin maintenance or enable schema writes while a gate is unmet.
2. Stop and drain application writes, including background jobs. The
   maintainer permits the capstone database cutover without a scheduled
   maintenance window. Keep operator and deployment smoke access
   available while blocking normal traffic. Record the current image
   digests, database target, applied migration and a fresh UTC restore
   timestamp **after** draining writes and **before** migration.
3. Verify **HTTPS Only** on both target apps and that backend traffic enters
   exclusively through App Service HTTPS ingress. Follow the
   [frontend hosting guide](../../frontend/README.md#frontend-https-and-cookie-sessions):
   set sticky `Hosting__AppServiceHttpsOnly=true` on both apps and remove
   `Hosting__TrustedProxyAddresses` and every indexed entry, and leave
   `Auth__AllowLocalHttp` and `ASPNETCORE_FORWARDEDHEADERS_ENABLED` unset.
   Configure each API's exact frontend HTTPS origin in a slot-sticky
   `Cors__Origins__<index>` setting, preserving other reviewed origins.
   `Auth__PublicOrigin` alone does not satisfy the CSRF origin check.
   Apply the reviewed migrations and deploy the matching frontend and API
   digests while traffic remains restricted. In addition to HTTP health
   checks, complete the SEC-06 checklist below and use an authorized test
   account to create a contact with email and phone, read it back, and confirm
   missing required fields are rejected without a write. Reopen traffic only
   after these checks pass. On failure,
   keep traffic restricted and fix forward or restore SQL to a new database
   at the recorded point, verify it, and repoint the prior pair. Account for
   any writes made after that point.

On 2026-12-16, an isolated Rancher test against disposable SQL verified
that the published `1e643e4` Preview pair created and persisted a contact
after migration, and rejected the old payload with HTTP 400. Restoring the
`v0.2.0` pair over that schema left health and local sign-in green but
contact creation failed with HTTP 500 / SQL 515. This does not replace
the hosted identity test or the
[failed publish smoke evidence for `1e643e4`](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/49876368265).

The refreshed `c996bc6` candidate has seven pending migrations. In a separate
disposable SQL Server rehearsal using its exact backend image and a scoped
SQL login, the current hosted grant set failed at `PersonContacts` with
SQL 230. The same batch completed through `LeaseRenewalMemberships` after
adding table-level `SELECT` on `dbo.People` and `REFERENCES` on `dbo.Leases`.
This verifies the proposed grant set locally, not the hosted Entra login.
After the rehearsal, those two grants were applied and read back for each
hosted migrator in its own database. The workflow write gate recognizes the
exact seven-migration batch, not a version range. Both apply switches remain
off; neither hosted database was migrated.
The hosted settings readback also found no matching `Cors__Origins__*`
entry on either API target. Add it during maintenance before browser smoke.

The original [publish run for `c996bc6`](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/49890319798)
failed all seven browser scenarios. With the disposable frontend origin
set to its actual port and the existing per-scenario restart enabled, the
published-image smoke passed all seven locally using that same ACR pair.
The fixes still need reviewed GitHub CI evidence before a live cutover.

## SEC-06 transport and header checks

On each approved target, record the UTC time, both image digests, and the
serving build IDs from the frontend's `/health/live`. Do not infer this
evidence from a successful image publish.

1. Read back **HTTPS Only** on both apps or slots and verify that neither
   container is directly exposed. Verify HTTP to `/sign-in` redirects to the
   same frontend HTTPS host and path without following the redirect. Check
   API ingress through an approved path if normal direct access is restricted;
   a `403` outside that path proves neither a redirect nor the API headers.
   Do not relax access restrictions to perform the check.
2. Verify HTTPS `/sign-in` returns `200` with a single HSTS header
   `max-age=2592000`, an enforced nonce CSP with `frame-ancestors 'none'`,
   `X-Content-Type-Options: nosniff`, and `Referrer-Policy: no-referrer`.
   Check HSTS on a same-origin API response too. From an approved path,
   verify HTTPS API ingress returns HSTS, nosniff, and no-referrer. Do not
   require an HTML document CSP on JSON responses.
3. Use a fresh approved synthetic account for the existing Secure CSRF cookie,
   Entra sign-in and authorized write checks. Record only outcomes, never
   cookie values, tokens or personal data. Keep HTTPS Only enabled during
   rollback: a browser may retain HSTS for up to 30 days.

Baseline on 2026-12-17: staging served both containers from
[Preview build `50113355313-1`](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/50113355313).
The frontend redirected HTTP `/sign-in` to HTTPS; the HTTPS response included
the required CSP, nosniff and referrer policy but no HSTS. The direct staging
API returned `403 Ip Forbidden` from the checking network. This is baseline
evidence, not verification of the new policy or the authenticated hosted flow.

## Migration identity setup (2026-12-16)

The separate `clteam-preview-sql-migrate` and `clteam-prod-sql-migrate`
identities have contained users only in their matching databases. Both
databases were at `20261213200857_BuildingStatusOptions` when these grants were
applied. The following grants were initially provisioned for the forward
batch through `20261215191500_UnitAvailability` at Preview `399da09`.
They were not sufficient in the later rehearsal above:

- Database `CONNECT` and `CREATE TABLE`, plus `ALTER` on schema `dbo` to
  create `LeaseDrafts`, create its indexes, and alter existing tables.
- `REFERENCES` on `dbo.Households` and `dbo.Units` for the new foreign keys.
- `SELECT` on `dbo.People.Id` and `UPDATE` on `dbo.People` for the contact
  backfill.
- `SELECT` and `INSERT` on `dbo.__EFMigrationsHistory` for forward migrations.

`ALTER` on `dbo` is elevated schema access, not table-only access. Review
each new migration batch and remove grants when no longer needed. Neither
identity has `db_owner` or database `CONTROL`. Checked permissions under
SQL impersonation and read back the grants; no federated SQL login or
migration run was performed.

`SQL_MIGRATION_AZURE_CLIENT_ID` was set and read back for each existing
environment on 2026-12-16. The job uses the existing SQL probe identity only to
open and clean up its temporary single-IP rule (`gha-<target>-migrate-*`).
Each probe identity now also has the immutable GitHub environment subject;
the existing credential and firewall permissions were retained.
The migrator has no Azure firewall permissions. It receives a short-lived
SQL access token through a private, read-only file and runs only the
one-shot EF command, not the web host, seeding or admin bootstrap.
On interruption, verify that the runner rule was removed; otherwise remove
that exact rule before further runs. On migration failure, inspect the
history before retrying and keep both app images unchanged.
Release-tag protection and approval bypass changes were deferred, not resolved.
