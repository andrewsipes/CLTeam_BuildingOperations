# Feature spec: M3 occupancy and leases (retrospective)

- Requirements: [M3 (#11)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/11);
  baseline and implementation: [feature-spec index](README.md).
- Evidence: [occupancy API](../../backend/Modules/Occupancy/OccupancyController.cs),
  [resident move-in](../../backend/Modules/Occupancy/ResidentsController.cs),
  [scheduled operations](../../backend/Shared/ScheduledOperations.cs).

## BE-C08 reliability update (2026-12-22)

[BE-C08](be-c08-scheduled-jobs.md) bounds each reminder candidate batch at
100 distinct pending leases in ID order; recipient fan-out is not limited
to 100. Subsequent runs advance through the backlog without resending
existing lease/account keys. Building/unit guards, eligibility rechecks,
audience and natural-ending rules remain unchanged. Safe committed-run logs
supplement the existing instance-local health; no schema or API changes.

## M3-06 natural ending after unit archival (2026-12-30)

On Preview `0b17c1641c956e8ab04df10142a1e73254a99885` (Main checked at
`ff238f44d617d909114a0ce756c59c028f24e952`), a manager can archive a fully
billed unit after its lease expires but before the worker records `Ended`.
The scheduler now takes the same unit lock without rejecting that archived
unit, records `Ended` and its audit entry once, and still excludes archived
units from expiry reminders. The unit stays archived. Manager write guards,
lease dates, recipient policy, and the API and SQL schema are unchanged.

The SQL regression archives through the floor-layout API before running
the worker. It reproduced `unit_archived` on unchanged Preview. With the
fix, 21 focused SQL tests passed, including the new case, UTC date
boundaries, recipient deduplication, and existing archival guards. On
unchanged Preview, 12 scheduler tests and the M3-06 cross-building Chromium
reminder scenario passed. These are local results. The
[Preview rollout run](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/52832158393)
stopped at a separate billing smoke check (`POST billing-runs`, 409 instead
of 201); hosted deployment was not verified.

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

## M3-05 as-of-date occupancy history (2026-12-28)

For [M3-05 (#29)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/29),
extend the existing M2-07 Unit Detail history with a dated people lookup.
Baseline: Preview `12278fa72746e982a37ef9c2ec2644654d99b07e`; Main checked at
`ff238f44d617d909114a0ce756c59c028f24e952`. Preserve the existing history,
archived unit access, lease visibility, and independent view states.

- Building managers for the unit's building and read-only administrators can
  answer who lived in a unit on a selected calendar date. A household member
  counts as an occupant only when membership, a non-cancelled effective lease
  and recorded occupancy all cover that date. Start dates are inclusive and
  end dates exclusive. An open occupancy or membership period does not
  extend the lease. The model does not designate individual primary tenants.
- Record ownership as a separate capacity, not proof of residence. Show a
  person once with both labels when both facts apply. Use current display
  names, not reconstructed historical names; logically deleted contacts keep a
  generic historical label. Do not expose contact fields or financial terms.
- Reuse unit-detail scope, bounded paging and private reads. Residents and
  technicians keep their existing unit views but cannot query the roster.
  Archived units still resolve by their retained ID. No migrations or new
  data are needed.
- Verify the boundaries and redaction in SQL, and use seeded unit 4B to
  verify the date form, selected-day occupants, ownership labels and access.

Local verification against the baseline above:

- `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~UnitDetails|FullyQualifiedName~ApiContractTests'`:
  29 passed, including inclusive/exclusive boundaries, historical ended leases,
  roster redaction and scope, and OpenAPI snapshot freshness.
- From `frontend`, `npm test -- src/unit-detail.test.tsx src/workspace-cache.test.ts`
  passed 14 tests. Lint, formatting, typecheck and client freshness also passed.
- `npm run test:e2e -- e2e/unit-details.spec.ts --reporter=list` passed all
  four scenarios on disposable production Compose with synthetic PX-08 data.
  Unit 4B on March 1 returned two occupants, one also an owner; the resident
  could still see their own lease but could not open the named roster.
- All 42 ARC-08 checker tests and the compatibility comparison against
  `origin/preview` passed. The existing 35 success-metadata gaps remain.
  The M5 transition test now reads the immutable approved contract instead
  of the working copy; its approval hashes and scope remain unchanged.

No hosted CI, deployment, or issue closure is claimed.

PR #374 review follow-up: the required `on` query parameter declares OpenAPI
`format: date` without changing strict `yyyy-MM-dd` parsing or the
`invalid_date` response. Every form submission refreshes the roster from
page one, even when the date hasn't changed. The browser scenario uses the
latest March 1 on or before the seed reference date and checks an empty date
before the earliest seeded ownership. Locally, the four focused SQL/API
cases, 14 frontend cases, and 42 API checker cases passed. Four Unit Detail
browser scenarios passed with the December 28 seed, and the M3-05 scenario
also passed with a February 1 seed. These are local checks, not hosted CI.

Accessibility follow-up: the roster announces its page and result count
(including zero) through a polite status that stays mounted through each
load. Keyboard focus stays on Next or Previous during paging and at the
first or last page; an unavailable control cannot start a request. Previous
rows clear while loading. The opt-in does not change other collections.
Local lint, typecheck, browser-test formatting, production image build,
15 focused frontend tests, and all four Unit Detail Chromium scenarios
passed. The Chromium test uses real SQL for the populated and empty
lookups, then a delayed synthetic response to verify multipage focus.
This is not a manual screen-reader or full accessibility audit.

## M3-07 lease access verification (2026-12-29)

[M3-07 (#31)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/31)
verifies the existing role and relationship checks, not a new access policy.
Baseline: Preview `cb59526e566ab34e4485ee6d373540dd486b9d07`; Main compared at
`ff238f44d617d909114a0ce756c59c028f24e952`. Both have the shared lease-read
policy and lifecycle controllers. Preview additionally has the M3-05 staff
roster, which does not expand resident or technician lease access.

| Caller | Effective lease reads | Lease changes |
| --- | --- | --- |
| Building manager | Building and unit lists and direct detail in the managed building | Create, draft, activate, amend, terminate, cancel, and renew within that scope, subject to lifecycle rules |
| Administrator without manager grant | Effective lease reads, with manager-only notes and termination reason withheld | No lease writes or draft management |
| Resident | Unit history and direct detail for leases overlapping the caller's dated household membership with a Resident grant for that building | None |
| Technician without another eligible role, or manager of another building | No lease payload, even by guessed direct ID | None |

The current per-unit lease collection returns an empty page when the caller
has no matching leases. Direct detail returns `404` if the lease is missing
or out of scope. The building-wide effective lease list remains staff-only;
draft list/detail and mutations require a scoped manager grant. A technician's
work assignment or household membership alone does not grant lease access.
An ended membership can still authorize the corresponding historical lease,
but membership ending at the next lease's inclusive start does not carry over.

The focused [permission regression](../../backend.Tests/PermissionTests.cs)
exercises the same unit with two successive leases, directly compares list
and detail results, and verifies that moving the Resident grant to another
building revokes both read paths. Existing [draft and terms](../../backend.Tests/LeaseIntegrityTests.cs),
[lease lifecycle](../../backend.Tests/LifecycleTests.cs), and
[unit-detail](../../backend.Tests/UnitDetailsTests.cs) tests cover scoped
writes, denial, archived history and secondary projections. No production
code, API contract, indexes, schema, policy, or data exposure changes are
introduced. The [API conventions](../architecture/api-conventions.md) and
[threat model](../architecture/threat-model.md) retain their current controls.

The targeted Rancher SQL run passed **10/10** tests:

```powershell
.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~M307|FullyQualifiedName~NamedHouseholdAndLeaseLookups|FullyQualifiedName~BuildingLeaseResidentNames|FullyQualifiedName~ManagerCanAmendEndAndCancelLeases|FullyQualifiedName~LeaseDraftsAreScopedToTheManagingBuilding|FullyQualifiedName~LeaseDraftDoesNotGrantResidentAccess|FullyQualifiedName~LeaseTermsCarryThroughActivation|FullyQualifiedName~EarlyTerminationPreservesLeaseHistory|FullyQualifiedName~UnitDetailsAreScoped|FullyQualifiedName~UnitDetailsKeepNeighbors'
```

The existing Unit Detail and lease lifecycle browser scenarios also passed
on the [M3-05 merged-image run](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/52402935175/job/162097252035).
That is earlier browser evidence, not a new browser run or a hosted deployment
check. The new regression and this documentation remain local until reviewed.

## M3-08 signed lease attachments (2026-12-29)

[M3-08 (#32)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/32)
attaches an already-signed PDF to an effective lease. Checked Preview
`496184904985bcbadc0da6f21ea0e7a6059d8ed9` and Main
`ff238f44d617d909114a0ce756c59c028f24e952`. The approved scope applies the
relevant [SEC-07 controls](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/137)
to this lease flow only; existing photo flows and shared policy acceptance
remain separate.

- A scoped building manager can attach one PDF to a non-cancelled effective
  lease for a non-archived unit. Archived lease documents remain readable to
  existing lease readers. Drafts cannot receive attachments, and an existing
  file cannot be replaced or removed in the application. A successful upload
  and its metadata-only audit record commit together; concurrent uploads have one
  winner. Later cancellation or natural ending does not erase the document.
- Existing effective lease readers can see attachment availability and
  download. This includes staff who can read the lease and residents with
  the correct grant and overlapping membership. Technicians, other-building
  managers, and unrelated residents gain no access; missing and inaccessible
  downloads return not found. The API rechecks scope on each request.
- Files are limited to 2 MiB and accepted based on a PDF version line, terminal
  marker and in-range cross-reference target, not client MIME or filename.
  Cross-reference stream object headers accept PDF whitespace between tokens.
  The original bytes are kept in private SQL storage. Both reads are
  `no-store`; the binary is served as a download with a server-issued GUID
  name and `nosniff`. There is no public URL or inline PDF preview.
- The original bytes are not rewritten, which could invalidate an existing
  signature. The application does not create or validate signatures,
  independently parse the entire file, scan for malware, or sanitize PDF
  active content. The path is limited to approved synthetic project data;
  broader file-safety review is needed before a real-data rollout.

The **Signed lease PDF** disclosure is available on the existing effective
lease list, unit lease history, and direct lease page. It loads private
metadata when opened and displays an empty state or a scoped upload/download
action. The upload form warns against real leases or personal data. If an upload
gets a conflict or its outcome is ambiguous, the disclosure keeps the error
visible while refreshing metadata so a committed document can be downloaded.
If the lease still has no document, a retry can reuse the selected file.
No existing lease response shape changes.

The additive migration was scaffolded with [Microsoft dotnet-ef 10.0.12](https://www.nuget.org/packages/dotnet-ef/10.0.12),
matching the existing EF Core Design version. The package declares MIT and
Microsoft authorship. The maintainer approved this exact tool and version
on 2026-12-29 for session-local migration scaffolding only; no application,
CI or repository dependency was added.

Local verification on this branch:

- `.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~M308|FullyQualifiedName~M307|FullyQualifiedName~ModuleBoundaryTests|FullyQualifiedName~VersionedOpenApiMatchesTheCurrentGenerator'`
  passed 8 cases, including concurrent upload, exact downloaded bytes,
  manager/resident/technician/other-building scope, invalid/oversized files,
  draft/cancelled denial, SQL immutability, and OpenAPI metadata.
- `.\scripts\Test-MigrationPolicy.ps1 -BaseRef origin/preview` passed with
  31 versioned migrations and no edits to integrated migration history.
- Frontend lint, typecheck and client freshness, three focused frontend
  suites (124 tests), and the API convention suite (42 tests) passed.
  Compatibility against Preview passed with 35 pre-existing metadata gaps.
- `npm run test:e2e -- e2e/unit-details.spec.ts --reporter=list` passed all
  five Chromium scenarios on a disposable Rancher SQL and production-image
  stack. The new case used a synthetic PDF and verified byte-for-byte
  download by the authorized resident. The stack and volumes were removed.

The December 30 review follow-up passed 13 focused backend cases, including
archived read-only access and four cross-reference stream header cases.
The focused M3-08 Chromium case verified the
[synthetic upload warning](../images/m3-08-upload-warning.png), the
[conflict and refreshed download](../images/m3-08-upload-recovery.png) in
a second manager tab, and a byte-identical resident download.

The post-merge follow-up passed three raw SQL constraint cases and 14 frontend
tests covering the picker, metadata retry, download retry, and read-only empty
state. The staff inventory remains staff-only. Residents with an authorized
lease link can still download an archived attachment; discovery of archived
leases without a known link is deferred.

These are local results, not deployment, shared SEC-07 completion, or closure.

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

### Integrated lease lifecycle (2026-12-16)

Managers can create a linked renewal draft from a non-cancelled lease.
The source determines unit and household; the form defaults to the prior
lease's exclusive end and permits a later start. The manager chooses the
new dates and terms. Known currency is prefilled; a deposit or note is not
silently copied from the old contract. Activation rechecks the predecessor
under the unit lock, applies normal overlap checks, and retains the link.

Renewal can explicitly continue household memberships ending on the
predecessor's exclusive end. This is opt-in. On activation the server
rechecks the current predecessor and memberships, adds a new period bounded
to the renewal, and leaves original membership history unchanged. Deleted
contacts, earlier departures, and people with already planned membership
overlapping the renewal are not copied. No account or role is provisioned.

Managers can cancel an unactivated draft. The timestamp is retained, the
draft stays in manager history, and it cannot activate or reserve dates.
The retained reference still prevents unit deletion and reclassification.
Activation and cancellation serialize under the shared unit lock.

Managers can terminate an active lease with a reason and exclusive effective
date of today (UTC) or later, strictly between start and current end. The
original end is retained. The building lock precedes the unit lock so
termination cannot shorten an issued period. Occupancy is shortened only
when the resulting interval is valid. A scheduled termination remains
effective until its date; recorded terminations cannot be undone by amending
the legacy lease route.

New draft, renewal and move-in forms record a three-letter currency code. An optional
deposit is an agreed amount in that currency, not a charge, receipt, refund,
or change to statement calculations. An explicit zero differs from an
omitted deposit. No historical currency or deposit is inferred. Existing v1
clients may still omit terms, and the legacy amendment preserves them.

The manager can review notes on drafts and recorded leases. Notes are bounded
plain text for lease handoffs; do not enter sensitive personal information.
They are retained with the lease, restricted to managers for its building,
and redacted from audit, as is the manager-only termination reason. Residents retain the same lease access and can
read their own currency and deposit, but not notes. Activation carries all
three fields without changing the existing overlap or billing checks.

Checked Preview `399da098e18461547de1dc9d7ea4ab209e7ac1d0` and Main
`d6d2cd42d320769a2423d2a514f62be58f082e39`. This slice preserves M3-04
activation, M3-07 lease scope, M2-02 date-based occupancy, M5 issued history,
and M7 structured audit. This combines the four unpublished slices in one
additive migration from Preview. Scheduled Ended and reminder behavior
remain out of scope (#30 / BE-C08).

Renewal and termination forms retain their inputs on a same-resource refresh;
success and non-field errors go to a focusable result outside the reloadable
rows. Lease amendments accept the same four fractional rent digits as drafts.

Local verification: 28 focused backend cases (including migration and
lifecycle), 10 lease-lock cases, 19 API contract tests, 68 frontend tests,
and all five Playwright scenarios passed. The combined browser scenario
scheduled termination, activated a linked renewal with new terms, rejected
the competing draft for overlap, then cancelled it and reloaded to verify
history and absence of an activation control. The upgrade fixture verified
that existing drafts and leases keep their ID, dates, and rent with the new
fields unset. This is local evidence, not merged or deployed Release evidence.

### Scheduled transition to Ended (2026-12-16)

The existing worker marks naturally expired effective leases **Ended** at
its first successful processing at or after their exclusive end date in UTC.
`EndedAt` records when the transition was persisted; `Until` remains the
effective end for occupancy, access, overlap, and billing, even before the
worker runs. This applies to retained expired leases too, without a migration
backfill. Cancelled or early-terminated leases and all drafts are excluded.

The worker processes a bounded batch, using the existing jobs lock and the
same unit lock as lease amendments. It rechecks eligibility after acquiring
the unit lock and writes a single System `lease.ended` audit event with the
state change in the same transaction. An ended lease cannot be amended or
reopened; a scoped manager can start a linked renewal instead.

This delivers the Ended transition portion of M3-06 (#30). The existing
manager reminders are unchanged; tenant reminders and the full BE-C08
job-health acceptance are not included.

Verified locally on Preview `399da098e18461547de1dc9d7ea4ab209e7ac1d0`
(Main checked at `d6d2cd42d320769a2423d2a514f62be58f082e39`): 15 focused
SQL cases, 19 API contract tests, 68 frontend tests, and all five Playwright
scenarios passed. The fixed-clock SQL case verifies the UTC boundary,
terminal exclusions, concurrent and repeated runs, the System audit event,
and renewal as the next allowed action. The browser case waits for the real
worker, reloads the history, and sees Ended with the renewal action but no
amendment control. API compatibility and migration policy passed.

### M3-06: tenant expiry reminders (2026-12-17)

This update supersedes the earlier manager-only reminder limitation, not
its historical verification claims. Checked Preview
`81d2feeb016f1ad74cacd0cbe845114d8d7802cd` and Main
`d6d2cd42d320769a2423d2a514f62be58f082e39`. The existing natural Ended
transition, SQL jobs/unit locks, audit, and transactional outbox are reused.

The worker selects non-cancelled, not-yet-ended effective leases with
`today UTC < Until <= today UTC + 30 days`. A lease whose exclusive end
is today is no longer upcoming; the existing ending job handles it.
Drafts never produce reminders. A scheduled early termination uses its
recorded effective end while that end is still upcoming.

Recipients are the existing enabled manager/admin audience plus enabled
accounts for non-deleted people with the building's Resident role and a
household membership overlapping the remaining lease interval. The approved
policy includes current and upcoming tenants, but excludes former members,
membership starting at or after the lease end, and membership ending at or
before the lease start. Ownership alone, a technician role alone, or a
Resident role for another building does not qualify.

Delivery is **in-app only**, using the existing `lease.expiring` kind and
`lease-expiry:{leaseId}:{accountId}` key. A manager who is also a tenant
receives one notice. The key stays unchanged when the end date is amended,
so existing manager notices are not resent and tenant notices are once per
lease/account, not once per date or worker run. A newly eligible account can
receive its first notice on a later run while the lease remains upcoming.
People without accounts cannot receive an inbox notice; no account or role
is automatically provisioned and no email/SMS delivery is added.

Recipient eligibility is evaluated when enqueuing. Existing inbox history
is not erased after membership or role changes; notifications carry only
kind, resource ID and delivery metadata, and opening lease data still requires
normal resource authorization. The review follow-up holds the building guard
before the unit guard and rereads the candidate lease while both are held.
It skips reminder locks when no eligible recipient lacks an outbox key.
One set-based SQL query discovers the pending leases regardless of how many
upcoming leases are already settled.
For the remaining candidates it rechecks the recipient set and existing
keys under the guards, so newly eligible tenants can receive their first
notice on a later run. A concurrent extension outside the window must not
consume the original lease's reminder key.

The inbox link opens the exact lease at `/residents?leaseId={id}`. The
authorized `GET /leases/{id}` response supplies the building, unit and
recorded dates; the building selected in the inbox is not used to resolve
the lease. The authorized building becomes the workspace selection and is
retained when following the link to its lease list. Inaccessible and unknown
leases return the same not-found response.
Local and Microsoft sign-in can return to this link without granting access.
The existing notification schema, database, service and transport are unchanged.
See the updated
[API conventions](../architecture/api-conventions.md),
[model](../architecture/data-model.md), [dictionary](../architecture/data-dictionary.md)
and [threat model](../architecture/threat-model.md).

Focused SQL/API acceptance cases in [ApiTests](../../backend.Tests/ApiTests.cs)
cover exact tenant/manager recipients, private inbox/read actions, the
exclusive UTC window and day-30 inclusion, existing-key compatibility,
concurrent/repeated runs, end-date amendment, and atomic rollback/retry of
notification delivery and Ended state. Existing
`ScheduledLeaseEndingUsesExclusiveUtcBoundaryAndIsFinal` covers the natural
end transition, terminal exclusions, audit, and finality. These checks do
not complete the separate BE-C08 workstream or certify a deployed Release.

#### Local acceptance ledger (2026-12-17)

| Criterion | Result and evidence |
| --- | --- |
| M3-04: clear overlap error, including racing activations | Verified on unchanged Preview `81d2fee`: 28/28 `LeaseIntegrity` SQL cases passed, including activation-vs-activation, activation-vs-create, all supported API writers, observed unit-lock contention and commit/rollback. No implementation change was needed. |
| M3-06: upcoming window and manager/tenant delivery | Verified locally: exact eligible recipients, day 30 included, expired-on-today excluded, current/upcoming membership, disabled/deleted/wrong-role/wrong-building exclusions, and newly enabled recipients. |
| M3-06: once per lease/account | Verified locally: dual-role recipients, duplicate membership, existing manager keys, date amendments, concurrent and repeated runs, and unchanged read state. |
| M3-06: natural Ended transition | Existing UTC-boundary/finality test passed; a notification-write failure also rolls back the Ended transition and success audit, and a retry commits once. |
| Inbox authorization and browser flow | SQL/API checks cover private reads and denied cross-account mutations. Chromium verified real manager/tenant worker delivery, one tenant reminder, mark-read, navigation to authorized leases, no later duplicates, and the existing renewal/cancellation/Ended flow. |
| Publication and closure | The local verification above preceded PR publication. Hosted CI and merged-target results are tracked separately on the PR; these local results do not establish deployed Release verification or authorize closure. |

Final focused SQL/API run: **28/28 passed**, including the three new
`LeaseExpiry` cases, existing scheduler/ending regressions and API contract
tests (including OpenAPI snapshot freshness). From the repository root,
with the existing Rancher endpoint selected for this process:

```powershell
$env:DOCKER_CONTEXT = 'default'
.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~LeaseExpiry|FullyQualifiedName~ScheduledLeaseEnding|FullyQualifiedName~AutoCloseExpiryLeaseReminderAndOverdueJobsAreRepeatable|FullyQualifiedName~ScheduledAuditUsesSystem|FullyQualifiedName~ScheduledJobsAreIdempotent|FullyQualifiedName~ApiContractTests'
```

The M3-04 baseline TRX is
`artifacts/tests/_346578c30750_2026-12-17_19_25_16_net10.0.trx`;
the final M3-06/contract TRX is
`artifacts/tests/_a32b066ce06b_2026-12-17_19_39_18_net10.0.trx`.
These ignored local results are not hosted artifacts.

The extended [M3 browser scenario](../../frontend/e2e/signature-scenarios.spec.ts)
passed **1/1** against current-source production images, isolated SQL and
synthetic PX-08 data at `http://localhost:18096`, using
`npm run test:e2e -- --grep 'M3: lease lifecycle' --reporter=list`.
The [synthetic tenant reminder screenshot](../testing/evidence/m3-06-tenant-expiry/m3-06-tenant-expiry-reminder.png)
shows the notification before the resident marked it read.
The disposable project's containers, volumes and network were removed;
retained application stacks were not changed. The unrelated repair and
month-end browser scenarios were not rerun.

Frontend lint, typecheck, format check and the production image build passed.
All **39** API-convention checker tests passed, and the compatibility report
against the checked Preview revision has zero failures. Its **40 existing
success-metadata gaps** remain visible and are not credited as fixed.

### PR #355 review follow-up

The hosted combined scenario reached the reminder, then timed out after a
session request was rate-limited. The Playwright lifecycle and cross-building
reminder checks are now separate cases so the existing disposable runner
restarts the backend between them. The reminder case starts with Aurora
selected and opens the exact Cedar 1A lease, checks the recorded end date,
and verifies the resident can mark the notice read. Production throttles,
test timeouts, and the per-scenario restart policy are unchanged.

On the review revision, all **8/8** browser scenarios passed using the
same restart-per-scenario runner as hosted CI against isolated Rancher
Compose and synthetic PX-08 SQL. The [inbox reminder](../testing/evidence/m3-06-tenant-expiry/m3-06-cedar-reminder.png)
and [Cedar lease details](../testing/evidence/m3-06-tenant-expiry/m3-06-scoped-lease.png)
are from this run. The two focused SQL/API runs passed **44/44**, including
observed worker lock contention during an amendment, the former-tenant
boundary, the redacted lease detail, safe Microsoft return destinations,
and regenerated OpenAPI freshness. Frontend lint, typecheck, formatting,
client freshness, and **37/37** workspace tests passed. The API compatibility
report still has zero failures and 40 existing metadata gaps. This does
not replace hosted CI or deployed Release evidence.

The second review follow-up was checked against Preview `0a6f632` and
Main `d6d2cd4`. A SQL regression holds the candidate building's write guard
while the worker completes a run with no pending reminders. The existing
amendment race still verifies the guarded recheck. The workspace regression
keeps the same mounted component across the detail-to-list transition,
and Chromium verifies that the Cedar 1A lease still appears after following
the list link. **8/8** focused SQL tests, **38/38** workspace tests, **8/8**
Chromium scenarios, and the new Preview C# whitespace gate passed locally.
No additional API or database contract changes were needed.

The final review follow-up replaces the per-lease prefilter with one SQL
query and reuses the same recipient and outbox-key predicates for the
guarded unit recheck. On isolated SQL Server, the new regression measured
the same number of reads in a settled worker run with one and five upcoming
leases. All **10/10** focused SQL cases passed, including lock avoidance,
the amendment race, and delivery to newly eligible tenants.

### Preview integration verification (2026-12-21)

The integration baseline is Preview
`4dfde0233a95a701066a940379b028f3367ab3f9`; Main was checked at
`d6d2cd42d320769a2423d2a514f62be58f082e39`. Lease-detail sign-in returns
and Preview's map-unit returns coexist. Each GUID hint is used only for its
fixed destination; neither grants access. The regenerated OpenAPI/client
retain both parameters and the scoped lease read. Existing recipient,
deduplication, Ended, map privacy and building-authorization rules remain.
No new schema, access pattern, service boundary or ADR decision is introduced.

Agent-run verification passed 56 focused SQL/sign-in/contract cases, 41
workspace cases, 39 API-checker cases and six documentation-checker cases.
Frontend lint, formatting, type checking, client freshness and production
build passed. All five changed C# files passed whitespace verification on
their staged LF representation in the pinned Linux SDK; the native Windows
checkout check reported CRLF line-ending differences.

On fresh disposable PX-08 SQL and production Compose images, Chromium passed
the map-detail sign-in/privacy case followed by the cross-building lease
reminder case, with a backend restart between them. This preserves CI order:
the reminder case grants the resident another building role, so running it
first would invalidate the map case's denied-building fixture. The disposable
port was explicitly allowlisted in that stack's CORS configuration; production
CORS and authorization were unchanged. The stack and volumes were removed.
These two cases do not represent a rerun of the full browser suite.

The refreshed ARC-08 report covers 126 operations with zero failures and 39
existing success-metadata gaps; it does not certify complete legacy metadata.
The [failed frontend image scan](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/50373565345/job/155406495482)
reported HIGH `CVE-2026-146838` in `libc6` `2.41-12+deb13u6`.
The [Debian tracker](https://security-tracker.debian.org/tracker/CVE-2026-146838)
listed that Trixie version as vulnerable without a fixed Trixie version.
The maintainer chose to keep the security gate blocking until a supported
fix is available. No image, dependency, ignore-list or scan-policy change
was made. Hosted CI and human approval remain outstanding.
