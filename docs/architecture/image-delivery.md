# Container image delivery

The [publish workflow](../../.github/workflows/publish-images.yml) builds the
web/API pair for a Preview commit or a version tag on `main`. The build job
has no Azure permissions. It uploads the pair only after both image scans
pass. Release also requires the [reused CI workflow](../../.github/workflows/ci.yml)
to pass on the tagged commit. The separate [SEC-08 secret gate](../operations/security-scanning.md)
requires both an original-image scan and an inherited-layer scan for each local
image; its temporary scan archive is not the image uploaded for publication.

The publish job uses OIDC for registry access. GitHub restricts it to
the matching environment (`acr-preview` or `acr-release`), and only the
Release environment requires separate approval. The registry identity is
scoped to ACR. Preview and Release identities are separate, but registry
RBAC does not isolate tags on their shared image repositories.

After pushing, the job pulls the matching tagged pair and runs controlled
migrations and a seeded smoke test on disposable Compose SQL. It records the
verified digests. The disposable frontend's random loopback port is recorded
before API startup and configured as the browser smoke test's trusted origin.
Like PR CI, the smoke runner restarts the isolated API per browser scenario
so one test cannot exhaust the next test's rate limits. This is publication
and CI verification, not deployment to a hosted environment. See the
[decision](../adr/008-acr-release-publishing.md),
[runbook](../rancher-startup.md), and [scan policy](../operations/security-scanning.md).

An opt-in SQL probe runs after a successful publish and smoke test. Preview
and Production reuse `acr-preview` and `acr-release`, respectively, but each
authenticates as a separate SQL-scoped identity. The probe checks hosted
connectivity without applying migrations. See the
[SQL probe setup](../operations/secrets-and-identity.md#hosted-sql-connectivity-check).

## Hosted App Service delivery

The default-on deploy job consumes the verified digests after publication.
Each target can be paused independently.
Under the proposed shared Basic plan, Preview and Release both update the two
main sites in one queue without slots or swaps. Separate deployment identities write the container
references without rewriting sticky runtime configuration. The same queued
job verifies or applies the approved forward SQL batch first, with a
separate federated identity and explicit per-target permission to apply.
The deployment reads the build ID from both verified images and waits for
both serving containers to report it through non-cacheable liveness.
It checks both destination configurations under the deploy identity before
SQL access. If SQL succeeds and firewall cleanup fails, the rollout is
still attempted and the cleanup failure remains visible.
See the [delivery runbook](../operations/app-service-delivery.md) and
[proposed ADR 011](../adr/011-digest-pinned-app-service-delivery.md).

## DB-C04 update (2026-12-10)

The same backend image also runs the one-shot `migrate` service. Successful
migration/application-login provisioning gates API startup; only that initializer
and SQL receive the SQL administrator credential. The API uses a mounted
application secret and limited CRUD grants. Explicit seeding remains separate
from schema upgrades. The published-pair smoke test now asserts PX-08 volumes
and replays both signature scenarios through the HTTPS website proxy using real
local sessions. Release images retain Development/Local only for isolated demo
verification, not production authentication. See
[ADR 009](../adr/009-controlled-database-initialization.md) (Proposed) and
[migration/seed rules](migrations-and-seed.md).

## Verification integration fix (2026-12-11)

The original PR CI and published-image checks used disposable certificates
on both hops. That configuration was superseded by the
[certificate-free Compose update](../specs/ops-c04-deployment-and-bootstrap.md#certificate-free-local-login-2026-12-11).
PR CI and tagged-image verification now exercise HTTP loopback authentication
and both signature scenarios without a certificate. That smoke does not
validate the separate hosted TLS boundaries. Scan thresholds, exceptions,
database schema, and API contracts are unchanged.
