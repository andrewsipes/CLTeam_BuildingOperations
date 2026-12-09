# Feature spec: M3 occupancy and leases (retrospective)

- Requirements: [M3 (#11)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/11);
  baseline and implementation: [feature-spec index](README.md).
- Evidence: [occupancy API](../../backend/Modules/Occupancy/OccupancyController.cs),
  [resident move-in](../../backend/Modules/Occupancy/ResidentsController.cs),
  [scheduled operations](../../backend/Shared/ScheduledOperations.cs).

## Problem and scope

Building managers need to record who occupies or owns each unit and for
which dates. Residents need scoped access to their own history, and
historical changes must not invalidate issued billing.

## Acceptance criteria and current evidence

- **M3-01–02, 05:** Building-scoped people and households support dated
  membership, ownership and occupancy records. Move-in creates the related
  records atomically; Preview supports versioned edits and protects issued
  financial periods from historical rewrites.
- **M3-03–04:** Lease creation and amendments enforce valid periods,
  non-overlap, and residential unit scope. The current design uses date
  ranges and cancellation rather than the complete named Draft/Active/
  Ended/Terminated state machine. SQL integration covers concurrent overlap.
- **M3-06–08:** The scheduler sends a deduplicated upcoming-expiry notice
  to managers; this is not evidence of a tenant recipient or a persisted
  Ended transition. Managers mutate within their buildings; residents'
  reads are scoped, and technician access is not granted by the technician
  role alone. Signed PDF attachments are not part of this slice.

## API contract

Under `/api/v1`, building people, residents, households and leases have
building-scoped routes. `/households/{id}/members`, `/units/{id}/owners`,
`/units/{id}/leases`, and `/leases/{id}/occupancy` record effective dates;
update requests carry the current version. Invalid periods return 422;
conflicting state such as overlap or a common-space lease returns 409.
See the [versioned contract](../openapi/v1.json).

## Data changes

SQL Server stores people, household and building scope, dated membership
and ownership, leases, and occupancy separately. The
[building-person migration](../../backend/Migrations/20261201210352_BuildingPersonScope.cs)
supports building scope without duplicating global identity. This spec
does not change existing data or lifecycle rules.

## Test cases

[ApiTests](../../backend.Tests/ApiTests.cs) cover atomic move-in, date
and state errors, concurrent overlap, and repeat-run expiry processing.
[LifecycleTests](../../backend.Tests/LifecycleTests.cs) cover versioned
amendments, scoped editors, and billing-history protection.
[DB-C03 integrity evidence](../architecture/data-integrity.md) adds controlled
SQL lock contention, commit/rollback, interval-boundary and cross-writer proofs
for this same invariant, without expanding the product lifecycle.
[PermissionTests](../../backend.Tests/PermissionTests.cs) cover
cross-building denial. Verify complete lifecycle and recipient behavior
before claiming M3 completion.
