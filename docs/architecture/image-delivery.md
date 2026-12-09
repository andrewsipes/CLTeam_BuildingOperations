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
