# Container image delivery

The [publish workflow](../../.github/workflows/publish-images.yml) builds the
web/API pair for a Preview commit or a version tag on `main`. The build job
has no Azure permissions. It uploads the pair only after both image scans
pass. Release also requires the [reused CI workflow](../../.github/workflows/ci.yml)
to pass on the tagged commit.

The publish job is the only job with OIDC permission. GitHub restricts it to
the matching environment (`acr-preview` or `acr-release`), and only the
Release environment requires separate approval. The registry identity is
scoped to ACR. Preview and Release identities are separate, but registry
RBAC does not isolate tags on their shared image repositories.

After pushing, the job pulls the matching tagged pair and runs controlled
migrations and a seeded smoke test on disposable Compose SQL. It records the
verified digests. This is publication and CI verification, not deployment
to a hosted environment. See the [decision](../adr/008-acr-release-publishing.md),
[runbook](../rancher-startup.md), and [scan policy](../operations/security-scanning.md).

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

PR CI and the published-image harness explicitly configure frontend HTTPS and
generate a disposable certificate before startup. Compose supplies the configured
frontend certificate as an additional Node CA so its readiness check validates
the local certificate; external probes use the same certificate with `--cacert`.
Both runners use `docker-compose.https.yaml` to preserve HTTPS on the frontend-to-API
hop, including the certificate's `backend` DNS name. This keeps secure anti-forgery
cookie generation on HTTPS without trusting arbitrary forwarded headers or
relaxing cookie policy. The API's unauthenticated health probe remains HTTP.
The optional local HTTP mode remains unchanged when no TLS files are configured.
Windows credential tests cover readiness in both modes and environment cleanup.
No scan thresholds, exceptions, database schema, or API contracts change.
