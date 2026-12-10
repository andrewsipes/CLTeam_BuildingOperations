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
Compose HTTPS/readiness/proxy checks and High/Critical image scans remain
the validation gates. This changes neither deployment topology, API behavior,
SQL schema, data-model relationships, nor the data dictionary; no ADR decision
or acceptance status changes.

On 2026-12-10, the API [base image](../../backend/Dockerfile) moved to
ASP.NET Core/.NET `10.0.16` on the same Ubuntu Noble chiseled-extra variant
to address High runtime findings. The upstream image still contains
`libc6=2.39-0ubuntu8.12`, so retain the existing `2.39-0ubuntu8.13` overlay.
The SDK, frontend image, and release gates are unchanged.

## Test cases

[LocalAuthTests](../../backend.Tests/LocalAuthTests.cs) cover repeated
admin provisioning and Entra-mode denial. [Rancher guard tests](../../scripts/Test-RancherGuard.ps1)
and #283's Compose/simulation evidence cover launch guardrails, not image
publication or live startup. Verify a real tag, migrations, readiness, and
the smoke flow against an isolated fresh volume for OPS-C05.
