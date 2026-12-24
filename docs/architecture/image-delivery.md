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

## Backend package archive snapshot (2026-12-24)

The backend's chiseled runtime overlay keeps `libc6=2.39-0ubuntu8.13`, but
obtains its APT metadata and package from the official Ubuntu snapshot at
`20261222T180000Z` because the live archive no longer indexes that version.
The temporary build stage uses the pinned runtime image's CA bundle for
HTTPS and fails if any package-index update fails.
The pinned base images, package version, APT authentication, runtime
contents, and image-scan and publication gates are unchanged. Snapshot
availability is an external build dependency and does not replace ongoing
vulnerability assessment or the planned move to an updated upstream image.
This changes no service, API contract, SQL schema, access pattern or data model.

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

## Frontend musl runtime (2026-12-22)

The frontend builder and runtime filesystem now share the approved
`node:24.23.0-alpine3.25` index digest
`sha256:c20202e30389495313c0525dea9595a486ff2b09dda6bdf40bf95706e2498a54`.
This removes Debian glibc and its unfixed CVE-2026-146838 rather than
suppressing it. It supersedes the December 9 frontend libc overlay only;
the backend's Ubuntu overlay remains unchanged.

A preparation stage retains the existing CA bundle, Node and musl runtime
libraries, removes npm/Yarn/Corepack, APK and BusyBox/shell packages, and
recreates the non-login UID/GID 65532 records. The final `scratch` stage
copies this cleaned filesystem, including installed-package metadata and
retained notices, not the original SDK layers. It is not Google's Distroless
image. `/nodejs/bin/node`, port 8090, the custom server, standalone assets
and the writable, non-root-owned Next cache retain their existing contracts.
Both offline helpers request musl native packages; regenerate old glibc caches.
No npm lockfile change or glibc compatibility package is required.

PR CI and publication run
`./scripts/Test-FrontendImage.ps1 -Image <built-frontend-image>` against the
immutable local image ID. It checks libc identity, user/CA/cache behavior,
absence of runtime tooling and actual native Sharp PNG processing. A production
Next build exercises the musl SWC/build dependencies. Existing HTTP/browser,
all-severity image-secret and High/Critical vulnerability gates still apply,
including unfixed findings. The checks are not a hosted deployment or proof
that future base-image findings cannot arise. See the
[exact-image approval and licenses](../dependency-vetting.md#frontend-musl-base-2026-12-22)
and [ADR 006 amendment](../adr/006-nextjs-frontend.md#frontend-container-runtime-amendment-2026-12-22).

This deployment-dependency change adds no service, API route/header/schema,
authentication authority or SQL access path. The current API conventions,
ERD, data dictionary and DB-C05 index evidence remain valid without no-op edits.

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
