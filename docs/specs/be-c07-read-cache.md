# Feature spec: Backend read caching

- Spec author: GitHub Copilot (AI-assisted implementation; human review pending)
- Work item: [#103 / BE-C07](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/103)
- Architecture decision: [ADR 005](../adr/005-local-read-cache.md)
- Verification evidence: [browser and real-SQL checks](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/103#issuecomment-7521962448)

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

### Local Rancher smoke test

Configure a private `.env` for `Development` and `AUTH_MODE=Local`. Follow the
[HTTPS and Rancher startup guide](../rancher-startup.md). From the feature
worktree in WSL, with ports 8090 and 8080 free:

```bash
pwsh -NoProfile -File scripts/Initialize-LocalHttps.ps1
READ_CACHE_LOG_LEVEL=Debug bash scripts/deploy-rancher.sh \
  --project-name be-c07-smoke --offline-frontend --ensure-local-admin --seed
docker compose --project-name be-c07-smoke logs --no-log-prefix backend \
  | grep '"CacheOutcome"'
```

For local authentication, sign in at `http://localhost:8090`, then open
`http://localhost:8080/swagger` in the same browser. Get a synthetic building
ID from `GET /api/v1/buildings`.

1. Request `GET /api/v1/buildings/{id}/map` twice within 30 seconds, without
   writing between reads. Expect `MapGeometry` `miss`, then `hit`. Add a
   synthetic unit to that building using its Properties screen. The screen's
   automatic map refresh may be the first `miss`; a subsequent Swagger read
   may already hit the refreshed entry. Both should include the new unit.
2. Request `GET /api/v1/dashboard` twice within 30 seconds as the same
   administrator. Expect `LegacyDashboard` `miss`, then `hit`. Create a
   synthetic repair for a unit in that building. The next dashboard read should
   miss and show the larger `openWorkOrders` count. Use the legacy API endpoint
   in Swagger, not the live role dashboard UI.
3. Check `State.CacheTarget`, `State.CacheOutcome`, and `State.CorrelationId`
   in the backend JSON logs. A successful background job also invalidates the
   cache; if one runs between the two reads, repeat the pair.

Run the launcher without `READ_CACHE_LOG_LEVEL=Debug` to stop emitting debug
cache logs. Stop the test project with `docker compose --project-name
be-c07-smoke stop` to retain its synthetic SQL volume.

### Browser verification

On 2026-12-08, the feature patch was applied to refreshed `preview` at
`509ca75` for a disposable source-built Rancher stack over HTTPS. Chromium
used the real frontend sign-in form and Swagger **Try it out**, with only
synthetic records:

| Target | Observed sequence |
| --- | --- |
| Map geometry | `miss`, `hit`, then `miss` after adding a unit in Properties; the refreshed UI and Swagger both showed the new unit. |
| Legacy dashboard | `miss`, `hit`, then `miss` after submitting a repair in Maintenance; the API's open repair count increased by one. |

Backend JSON events matched each response's correlation ID and contained no
cache keys or payloads. A separately signed-in manager received `404` for the
administrator's warmed map and saw only their scoped dashboard count.

## Open questions

None blocking. On 2026-12-08, rechecked `main` at `aab77de` and integrated
`preview` at `f791161`. The source and tests still match the browser-tested
integration; the later Preview merge updated documentation and PR guidance.
