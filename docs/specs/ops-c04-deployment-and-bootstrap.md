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

The launchers keep SQL in the persistent named volume. Bootstrap and seed
are explicit options, not reset instructions. Apply the existing migrations
under controlled startup and supply credentials through private configuration;
this spec changes neither the schema nor stored data.

## Test cases

[LocalAuthTests](../../backend.Tests/LocalAuthTests.cs) cover repeated
admin provisioning and Entra-mode denial. [Rancher guard tests](../../scripts/Test-RancherGuard.ps1)
and #283's Compose/simulation evidence cover launch guardrails, not image
publication or live startup. Verify a real tag, migrations, readiness, and
the smoke flow against an isolated fresh volume for OPS-C05.
