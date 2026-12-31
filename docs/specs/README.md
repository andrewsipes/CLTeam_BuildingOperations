# Feature specs

The core backfill describes [`preview` at `d51a43c`](https://github.com/andrewsipes/CLTeam_BuildingOperations/commit/d51a43c592cbb85715ada8112d7f704e173d6b95).
It is retrospective. It records implementation and test coverage, not a new
test run, a release certification, or proof of spec-first authorship.

| Review order | Workflow | Main implementation evidence |
|---|---|---|
| 1 | [M1: Identity, roles, and sessions](m1-identity-and-sessions.md) | [#153](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/153), [#269](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/269), [#278](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/278) |
| 2 | [M2: Properties and floor maps](m2-properties-and-floor-maps.md), [M3: Occupancy and leases](m3-occupancy-and-leases.md) | #153, #278, [#275](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/275) |
| 3 | [M4: Maintenance lifecycle](m4-maintenance-lifecycle.md) | #153, #278, [#282](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/282) |
| 4 | [M5: Utilities, billing, and payments](m5-utilities-and-billing.md) | #153, #278, [#280](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/280) |
| 5 | [M6: Announcements and notifications](m6-announcements-and-notifications.md), [M7: Audit and reporting](m7-audit-and-reporting.md) | #153, #278, #280 |
| 6 | [OPS-C04: Deployment and bootstrap](ops-c04-deployment-and-bootstrap.md) | #153, [#264](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/264), #278, [#283](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/283) |
| 7 | [OPS-C05: Release publishing](ops-c05-release-publishing.md) | Builds on the Preview path in #294 and #300; Release runtime evidence pending |
| 8 | [DB-C04: Migrations and reproducible seed](db-c04-migrations-and-seed.md) | Local initialization, PX-08 fixtures, migration/upgrade tests and localhost signature replay; remote evidence pending |
| 9 | [OPS-C08: Release notes and records](ops-c08-release-records.md) | Local draft generation, Main/SemVer validation, team checklist, and historical v0.1.0 sample; no promotion or publication |
| 10 | [DB-C05: Query index plan and evidence](../architecture/index-tuning.md) | Ten source-backed query patterns, two measured index replacements and paired actual SQL plans; M6 contracts retained |
| 11 | [BE-C08: Reliable scheduled operations](be-c08-scheduled-jobs.md) | Reuses existing jobs/health; resolution-aware deduplication, bounded pending reminders, guarded overdue checks and committed-run logs |
| 12 | [DB-C06: Programmable SQL objects](../architecture/programmable-data-objects.md) | Two inline functions, a live financial reconciliation view, reused audit trigger, and real-SQL migration/financial tests |
| 13 | [BE-C01: API style and module boundaries](../architecture/api-module-boundaries.md) | Existing .NET 10 controller monolith, Proposed ADR 001, seven logical modules and compiled dependency checks |

The [FE-C01 spec](fe-c01-frontend-foundation.md) already covers the frontend
foundation. Its documented plan preceded the integration PR, not the earlier
prototype. The [OpenAPI document](../openapi/v1.json) is contract evidence, not
a substitute for a feature spec or end-to-end verification.

[ARC-08: API conventions and checks](arc-08-api-conventions.md) documents the
existing contract and its ongoing maintenance gates, without introducing new
ETag/idempotency-header behavior or claiming legacy metadata is complete.

[PX-03: consistent client and server validation](px-03-consistent-validation.md)
records the approved shared message policy, full-path field matching and
local verification. MVC and the API's domain/authorization rules remain
authoritative; implementation publication and human review are pending.

For new major features, use the [template](feature-spec-template.md), version
the spec before starting AI-assisted implementation, and link it from the
implementation PR. For [AI-03](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/148),
verify **two qualifying specs per participant** using author attribution,
the versioned spec revision/date, and the linked implementation PR. Keep
that evidence separate from this backfill; do not credit historical authors
or close AI-03 without supporting records and review.
