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

## M3-03 / M3-04: draft activation (2026-12-15)

[M3-03 (#27)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/27)
adds an explicit Draft-to-Active path for a manager leasing a residential unit
to an existing household in the same building. Drafts can overlap each other
and effective leases. They use an independent `LeaseDrafts` table, so saving a
draft does not reserve the unit or affect occupancy, resident access, billing,
or scheduled reminders. Dates remain half-open: `[From, Until)`.

The Residents & leases page saves drafts and shows them in a building-scoped
list. The manager reviews the unit and dates before activating. Activation
preserves the draft ID, inserts an effective lease, removes the draft, records
the audit event, and commits under the unit lock. A conflicting activation
returns `409 lease_overlap` and retains the draft. A consumed draft is not
available for activation again (`404`). Cross-building and non-manager access
is denied by the same scoped manager policy used for other lease writes.

The existing v1 immediate lease creation and move-in requests keep their
published semantics. Existing leases are not backfilled; their date-based
reads and issued billing history are unchanged. This slice does not add draft
cancellation, early termination, renewal, currency, deposit, notes, or
scheduled transition to Ended. Lease expiry and tenant reminders remain
separate [M3-06 (#30)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/30)
and [BE-C08 (#104)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/104) work.

For [M3-04 (#28)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/28),
the [SQL integration tests](../../backend.Tests/LeaseIntegrityTests.cs) race
two overlapping draft activations and also race activation against immediate
creation. Each race expects one effective lease, one overlap conflict and
retention of any losing draft. The tests also check that resident lease
visibility and the map do not reflect a draft before activation.

### Related requirements and regression checks

| Requirement | Impact and evidence |
| --- | --- |
| [DB-C03 (#110)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/110) | The existing transaction boundary and half-open non-overlap predicate are retained. The [integrity](../architecture/data-integrity.md) and [transaction](../architecture/sql-transactions-and-pooling.md) specs now include draft activation alongside the legacy writers. |
| [M3-02 (#26)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/26) | The shared Residents & leases page gains a draft section; the ownership form, dated records and owner-based access rules are unchanged. Preserve the [M3-02 regression checks](../testing/m3-02-unit-ownership.md). |
| [FE-C11 (#96)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/96) | The same [Playwright suite](../../frontend/e2e/signature-scenarios.spec.ts) gains a supplemental manager draft test. The existing repair and month-end scenarios remain unchanged. |
| [ARC-08 (#208)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/208) | [API conventions](../architecture/api-conventions.md), [OpenAPI](../openapi/v1.json), and the [generated client](../../frontend/src/generated/openapi.ts) describe the additive routes. Legacy request and response contracts stay in place. |

Local verification based on Preview `1598640e81ad795a824719251175946ed148a1aa`:
10 focused tests passed on isolated SQL Server, including both activation
races, building scope, and the draft-to-effective-lease transition. The full
backend regression run passed 313/313 before the OpenAPI metadata-only
follow-up. With the final metadata, all 19 API contract tests passed, including
snapshot freshness and the documented `201` lease and `409` ProblemDetails
responses for activation. All 170 frontend tests and eight proxy tests passed;
the production build, generated-client check, and ARC-08 comparison against
that Preview revision also passed.

The [Playwright suite](../../frontend/e2e/signature-scenarios.spec.ts)
passed 3/3 on a disposable Rancher Compose stack with real SQL Server and
synthetic PX-08 data. In Chromium, the manager saved and reloaded two drafts,
activated one, saw a conflict for the other, and reloaded again to confirm
the resulting lease and retained draft. The resident did not see the draft
section. The original repair and month-end scenarios also passed. The run
retained `m3-drafts-saved.png` and `m3-activation-conflict.png` under local
`artifacts/playwright/`; it does not verify any deployed Release.

### Review follow-up (2026-12-15)

The draft response, audit, and SQL row use identical rent normalized to four
fractional digits. The review UI shows all significant stored digits and
names the activation control with the household, unit, dates, and rent.
Activation results survive list reloads and receive keyboard focus, so a
delayed conflict remains visible even if another activation succeeds first.

Draft creation, activation, and unit classification share the same unit
guard through commit. The SQL suite observes the blocked request before a
simulated activation commits or a unit becomes common space, then verifies
that the waiting request rejects the now-invalid change. Direct lease
creation and move-in also check classification under the guard.

Preview `a63bfe8` incorporates M1-03 contact fields and FE-C10 retry
behavior; both remain intact. The existing `LeaseDrafts` migration ID is
retained because it has already run on a local stack. It is additive and
independent of Preview's person-contact and person-deletion migrations.

On the integrated branch, 15 focused SQL/contract cases, all 19 API contract
tests, 72 frontend tests, and all three Chromium scenarios passed. Chromium
verified full-precision review and focus after activation; the component
test verifies a delayed conflict after another draft refreshes the list.
The generated client and ARC-08 compatibility against Preview also passed.
