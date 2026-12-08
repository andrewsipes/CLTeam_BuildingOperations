# Feature spec: Backend read caching

- Spec author: GitHub Copilot (AI-assisted implementation; human review pending)
- Work item: [#103 / BE-C07](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/103)
- Implementation PR and verification evidence: pending

## Problem and scope

The API caches floor-map geometry and legacy dashboard aggregates in a custom
dictionary for 30 seconds in each API process. It does not use one of the
specified cache mechanisms, and there is no hit/miss signal. Some explicit
transactions invalidate after saving but before committing, allowing a reader
to repopulate the active cache from the previous committed state.

## Existing behavior and integration

Checked [`preview` at `13c0c9e`](https://github.com/andrewsipes/CLTeam_BuildingOperations/commit/13c0c9ea99fc724ab39c28c3f8bfd34659e659af)
and [`main` at `aab77de`](https://github.com/andrewsipes/CLTeam_BuildingOperations/commit/aab77de6d2835ee912275f60838b47f1be38e484).
Both have the same [shared cache and write helper](../../backend/Shared/Changes.cs)
and the two existing cache targets. Preserve the scoped access and live role
dashboards from [#278](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/278)
and [#286](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/286),
the notification write paths from [#280](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/280),
and the separate browser cache and generated client from
[#291](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/291).
No overlapping open cache PR was found.

## Acceptance criteria

- Use ASP.NET Core `IMemoryCache` behind the existing wrapper. Repeated
  authorized reads of both targets hit the server cache within its TTL.
- A successful write invalidates cached results after commit. A rolled-back
  write does not invalidate or publish stale data, and a fill started before
  invalidation cannot repopulate the active cache.
- Opt-in debug logs show cache target, hit or miss, and request correlation
  without logging cache keys, account/building IDs, or response data.
- Tests and a reproducible local Rancher smoke procedure cover both targets
  and distinguish backend cache behavior from frontend caching.

## API and data impact

No route, payload, authorization, or database schema changes. Preserve live
map status projections and the legacy dashboard's caller-specific cache key.
Full HTTP output caching, distributed invalidation, new cached endpoints, and
frontend caching are out of scope.

## Test cases

- Real SQL: miss, hit, successful write, miss with updated data for both
  targets; a warmed cache does not grant an unauthorized map read or expose
  another caller's dashboard data.
- Real SQL: explicit commit invalidates, rollback leaves the cache intact.
  Deterministically hold a fill across invalidation and verify the next
  request cannot read its old value from the cache.
- Run the full backend suite, including OpenAPI drift. Verify representative
  diagnostics from a local run without relying on request duration.

## Open questions

None blocking. The next review should confirm both branches still preserve
the checked contracts before opening the implementation PR into `preview`.
