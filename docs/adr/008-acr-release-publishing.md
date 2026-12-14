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
