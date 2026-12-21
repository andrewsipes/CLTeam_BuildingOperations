# Feature spec: OPS-C05 Release publishing

- Work items: [OPS-C05 (#120)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/120)
  and [OPS-C07 (#122)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/122).
- Baselines checked: `preview` at `31e900b` and `main` at `aab77de`.

## Scope and integration

Keep the existing Preview SHA publishing flow from #294 and #300. Add a
versioned ACR publishing path for Release; this does not deploy a hosted
application or change how the team creates release records (#123).

## Acceptance criteria

- A push of `vMAJOR.MINOR.PATCH` must build the exact tagged commit. Reject
  malformed version tags and commits outside `main`'s first-parent history
  before publishing.
- Release requires the PR CI checks against that commit and scans the exact
  web and API images to publish. Unfixed High/Critical findings are blocking
  unless an approved, scoped, unexpired exception applies.
- Release uses the separate, approval-protected `acr-release` environment and
  registry-scoped Azure federation. Never reuse Preview federation or add a
  client secret.
- Push the matching pair under the version tag, pull it from ACR, apply
  migrations to disposable SQL before app startup, and verify localhost HTTP, admin
  provisioning, and synthetic seed. Retain vulnerability reports and record
  the verified registry digests.

## Contracts and verification

**DB-C04 update (2026-12-10):** the same tagged backend image now supplies a
one-shot migration/application-login provisioning service. The runtime API uses
a limited login and mounted secret. The disposable published-image smoke test
asserts the full PX-08 dataset and replays both signature scenarios over loopback HTTP
with real local accounts. Demo verification uses Development/Local even for
Release-built images; production local authentication is not enabled. See the
[DB-C04 spec](db-c04-migrations-and-seed.md). Local built-image evidence does not
replace a passing approved Release publication/pull run.

**FE-C11 update (2026-12-14):** PR CI and the pulled-image check share the same
Playwright scenarios, including accessibility assertions and financial replay
checks. Both workflows retain synthetic screenshots. This does not change
the deployment target, image scan policy, or the database startup contract.

**2026-12-21 smoke-fixture correction:** the disposable pulled-image runner
must invoke `--seed-layout-features --exit` after the existing PX-08
`--seed --exit`, matching PR CI. The manager and administrator shared-map
scenarios require those structural features and retain their fixture,
persistence and resident read-only assertions. Reuse the existing explicit
layout seeder; do not change default demo seeding or seed hosted/retained SQL.
The isolated project, dynamic loopback port, least-privilege runtime,
scan thresholds, approval gates and hosted-migration admission remain unchanged.

**DB-C09 update (2026-12-15):** the publish workflow can run a read-only
hosted SQL check after successful Preview or Release publication when enabled
for that target. The check inherits the existing environment's gates, uses a
separate SQL identity per target, and leaves disposable SQL checks unchanged.
See the [setup guide](../operations/secrets-and-identity.md#hosted-sql-connectivity-check).

No application API, auth, schema, or storage change. Reuse the tagged Compose
contract, isolated smoke script, tests, and scan policy. Check valid and invalid
tags, off-main and side-branch commits, the publish gate, and Preview
regression. A real GitHub run from an approved `main` tag is required before
claiming Release acceptance. Do not create or move a release tag to test this PR.

## Hosted delivery follow-up (2026-12-16)

Checked Preview at `399da098e18461547de1dc9d7ea4ab209e7ac1d0` and Main at
`d6d2cd42d320769a2423d2a514f62be58f082e39`. Extend the publication workflow
without changing its scan, isolated smoke, or optional SQL probe gates.
After a successful publish, the Preview path updates only staging
and the approved Release path updates only production. Use the exact
verified registry digest pair, preserve runtime settings, and fail the run
if digest readback or hosted health checks fail. Both serving containers
must report the build ID read from the verified images before smoke passes.
Check deployment authentication and both destination configurations before
SQL access. Check the source ref before admitting the SQL step, not again
after a schema change. Report firewall cleanup failures without blocking the
matching rollout after successful SQL. Before either image changes,
verify the target's EF history or apply the reviewed forward delta using the
separate federated migrator. Applying migrations requires explicit target
opt-in; pending migrations otherwise block rollout. Both deploy paths are
on by default and independently pausable. See the
[runbook](../operations/app-service-delivery.md).

**Shared hosting follow-up (2026-12-19):** The maintainer approved
continuing automatic hosted Preview deployment on the same main sites
and retained SQL database used by Release, to eliminate the slot-capable
plan cost. Keep Release approval and per-path publishing configuration.
Serialize both hosted deploy paths in one queue; a schema mismatch blocks
either path before changing images. This is a capstone hosting concession,
not independent hosted Preview and Release infrastructure.
