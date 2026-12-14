# ADR 005: Local read cache with explicit invalidation

- Status: Proposed for review under [BE-C07](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/103)
- Date: 2026-12-08

## Context

The API already caches floor-map geometry and legacy dashboard aggregates per
process. The custom dictionary does not satisfy BE-C07's specified mechanisms,
and invalidation before an explicit transaction commits can let another reader
refill the cache with the previous committed data.

## Decision

Use ASP.NET Core's `IMemoryCache` behind the existing `ReadCache` wrapper.
Preserve the 30-second absolute expiration and both read targets. Authorize
before cache lookup; share map geometry only for the same building, and keep
legacy dashboard entries scoped to the caller and their access context. Map
status projections and role-specific dashboards stay live.

Invalidate after a successful implicit or explicit commit, not on rollback.
Use a generation in cache keys so a fill begun before invalidation cannot
populate the active generation. Entries from older generations expire
normally. Opt-in Debug logs report the read target, hit or miss, and request
correlation ID, without keys or cached values.

## Alternatives and consequences

Output caching would store entire responses rather than just the authorized
data projections this feature reuses. `HybridCache` is an option if measured
load justifies additional caching capabilities. `IMemoryCache` is available
in the existing ASP.NET Core runtime and requires no new package or service.
Each API instance can retain older results until its local entries expire;
this does not coordinate invalidation across instances.

See the [BE-C07 feature spec and verification](../specs/be-c07-read-cache.md).
