# Feature spec: M3 occupancy and leases (retrospective)

- Requirements: [M3 (#11)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/11);
  baseline and implementation: [feature-spec index](README.md).
- Evidence: [occupancy API](../../backend/Modules/Occupancy/OccupancyController.cs),
  [resident move-in](../../backend/Modules/Occupancy/ResidentsController.cs),
  [scheduled operations](../../backend/Shared/ScheduledOperations.cs).

## Problem and scope

### Required move-in contacts (2026-12-14, M1-03)

Atomic move-in now requires Email and Phone as well as the existing resident,
household and lease fields. The same person validation used by standalone
creation rejects invalid contacts before any person, household or lease is
written. Existing transaction, date, overlapping-lease and permission rules
are unchanged. Move-in still does not provision a login or grant a role.
Building-person edits require the person's current Version and return the
updated contacts and Version; administrators have a separate global editor.
Contacts are visible only through the existing authorized people projection;
the resident/technician name lookup is not expanded into a contact directory.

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

## M3-02 implementation update (2026-12-14)

Issue [M3-02 (#26)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/26)
is a bounded ownership slice, not completion of the wider M3 lease lifecycle.
Baseline: preview `cf30ad8dbf26c56dbfa3315411032a28a6826b6e`; main checked at
`aab77de6d2835ee912275f60838b47f1be38e484`. Reuse preview's resource policies,
versioned edits, structured audit capture, API conventions, and reproducible seed.
The open M2-01 inventory PR is not a dependency and is not merged into this work.

- Managers record each unit/person relationship separately, including co-owners,
  owners without accounts, historical intervals, and future intervals.
- A request must supply the owner and start date. Starts are inclusive; ends
  are optional and exclusive, and must be later than the start. Missing required
  JSON fields return 400; invalid date ordering/default dates return 422
  `invalid_dates`. Existing SQL foreign keys and `CK_Owner_Dates` remain in force.
- Creation returns a resolvable record `Location`. List/detail reads expose all
  ownerships to property readers, but only the caller's ownerships to residents
  with the building role. Other callers cannot read a record by guessing its ID.
  Existing mutation policy stays manager-only, including no administrator-only
  override. Updates require the row version; stale writes return 409
  `concurrent_change`. Records are ended by updating dates, not hard-deleted.
- Current owner relationships also qualify for existing resident-unit access,
  without requiring a lease; the Resident role and building scope remain required.
  Ended/future ownership does not grant current access. Shared map geometry
  remains deliberately building-wide; it does not authorize personal records.
- Ownership history is available for shared units as well as residential units.
  Shared-unit history does not request unsupported shared-unit leases/occupancy.
- Ownership share is optional in the requirement and is **not implemented**.
  No new uniqueness, same-owner overlap, or aggregate-share rule is invented;
  concurrent ownership by different people is explicitly supported.

No schema, service boundary, cache design, or deployment change is introduced.
The [model](../architecture/data-model.md), [dictionary](../architecture/data-dictionary.md),
and [Proposed ADR 002](../adr/002-database-engine-and-hosting.md) describe the
existing dated relationship and the effective-access extension. Test and manual
acceptance cases: [M3-02 verification](../testing/m3-02-unit-ownership.md).

### Subsequent preview integration (2026-12-14)

The baseline above records the initial implementation. PR #330 has since merged
M2-01 into preview, and this branch now integrates preview
`0694ed2efeef912a2f62ef2511043dae8092b17c`; main remains
`aab77de6d2835ee912275f60838b47f1be38e484`. This retains property inventory,
its migrations, and the ownership slice together without adding new ownership
requirements. Both updates to ADR 002 were preserved. Fresh SQL/API/property
regressions, frontend checks, and local deployment evidence are recorded in the
[verification update](../testing/m3-02-unit-ownership.md#integration-and-deployment-update-2026-12-14).
Manual browser acceptance and human approval remain outstanding; neither the
broader M3 workflow nor issue closure is claimed.
