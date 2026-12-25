# ADR 008: Build Release images from the tagged main commit

- Status: Proposed
- Scope: [OPS-C05](../specs/ops-c05-release-publishing.md)

## Decision

Build Preview images from the `preview` push and Release images from the
exact semantic-version tag on `main`'s first-parent history. Do not promote a
Preview digest as a Release build: the commit produced by promotion to `main`
can differ. Run the full CI checks and the exact-image scan gate before Release
publication. A separate, approval-protected GitHub environment authorizes the
Release publish job through Azure OIDC.

## Consequences

Release rebuilds the pair and can take longer than promoting a digest.
Each run verifies a fresh pull and records the resulting digests. This does
not provision hosted environments or change application/database architecture.
See the [delivery flow](../architecture/image-delivery.md) and
[Rancher runbook](../rancher-startup.md#published-tags-and-registry-access).

## Backend package snapshot (2026-12-24)

For reproducible backend builds, obtain the existing pinned Ubuntu libc
overlay from the dated official Ubuntu snapshot documented in the
[delivery flow](../architecture/image-delivery.md#backend-package-archive-snapshot-2026-12-24).
The image version and all scan, publication and deployment gates remain
unchanged. Snapshot availability and new security findings still require
maintenance; this amendment does not change this ADR's Proposed status.

## App Service HTTPS ingress (2026-12-16)

For hosted Entra applications, App Service HTTPS Only ingress can be the
backend's TLS boundary without a static worker-IP allowlist or forwarding
header trust. This requires explicit per-slot opt-in and no direct application
traffic to the container port. Local Compose remains separate. See the
[hosting contract](../specs/ops-c04-deployment-and-bootstrap.md#hosted-tls-and-retirement-of-proxy-ip-settings-2026-12-16).

## Hosted SQL verification (2026-12-15)

Keep hosted SQL verification opt-in and separate from publishing. A
successful publish can trigger a read-only probe under the same GitHub
environment but a distinct, server-scoped identity. Release retains its
approval and tag gates. The probe temporarily allows only the runner's IPv4
and cannot apply migrations or seed data. Reusing the environment ties
federation to the environment, not to one workflow. See the
[setup and cleanup guidance](../operations/secrets-and-identity.md#hosted-sql-connectivity-check).
