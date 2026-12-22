# Feature spec: M4 maintenance lifecycle (retrospective)

## BE-C08 reliability update (2026-12-22)

[BE-C08](be-c08-scheduled-jobs.md) keys automatic-close notifications by
work order and resolution timestamp. A manager can reopen and resolve a
closed repair and receive a new close event; repeating that same resolution
still produces one event. The seven-day minimum, later configured deadline,
SLA exclusions and transactional history/audit/outbox remain unchanged.
Committed-run counts and UTC timestamps are logged without repair content.
No maintenance HTTP contract or SQL schema changes.

- Status: Retrospective, reviewed against `main` at
  [`027b44c`](https://github.com/andrewsipes/CLTeam_BuildingOperations/commit/027b44c44567a9fce8d505f2699391af0d28748f).
  This is not a pre-implementation spec or a claim that M4 is complete.
- Requirements: [M4 (#12)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/12),
  capstone v1.4 sections 3.5 and 4.4. Documentation follow-up: [AI-03 (#148)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/148).
- Implementation: [#153](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/153).
  [#272](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/272) moved the existing inbox
  to `/notifications` without changing delivery.
- The sections below preserve the `027b44c` baseline. See the
  [Preview update](#preview-update) for changes since that revision and the
  [feature-spec index](README.md) for the review baseline and other workflows.

## Problem and scope

### Manager repair controls clarification (2026-12-15)

The engineer requested a scoped exception to the historical lifecycle: a
BuildingManager for the repair's building may move between any two distinct,
defined statuses, including reopening Closed/Cancelled and changing OnHold.
Cancelled remains labeled Rejected in the UI. Administrator-only, technician
and reporter transitions retain their existing rules and seven-day reporter
reopen window. Assigned still requires an enabled technician in the same
building; an override does not invent an assignment.

The Maintenance list retains title search, status filtering, sorting, paging
and links to details. Each detail page now groups status, priority, eligible
assignment and refresh in a top Repair management panel. Assignment remains
available in Triaged/Assigned; other roles retain their existing action buttons.
Pending management writes disable competing controls and refresh. Comments,
private notes, attachments, summary and status history remain on the page.

Managers may also change priority on terminal repairs without changing their
status. SLA due time remains measured from submission. A resolved repair's
auto-close deadline is recalculated from its original resolution time, never
from the priority edit. Entering Resolved starts a new resolution window;
leaving it clears obsolete deadlines. Direct Closed retains a genuine prior
resolution time, if any, rather than inventing one.

Required status/priority and eight-byte versions, same-status rejection, stale
write conflicts, immutable history/audit and atomic reporter notifications
still apply. No schema, new status, dependency or notification-content change
is introduced. This is a bounded M4-02 amendment, not completion of the M4
backlog or human acceptance of this uncommitted implementation. Historical
tables below remain evidence of their named revisions.

### M2-02 map correction (2026-12-15)

This supersedes historical statements below that Resolved work remains an
open map marker. Map operational state now uses caller-visible Submitted,
Triaged, Assigned, InProgress and OnHold orders only. InProgress displays
Under maintenance, above other active Open issue states; Resolved, Closed
and Cancelled contribute neither. Reopen to InProgress restores maintenance.
Manual Unavailable has higher display priority but does not mutate the
maintenance lifecycle. See the dated [M2-02 contract](m2-properties-and-floor-maps.md#m2-02-derived-status-extension-2026-12-15).

Residents need to report a repair and track its outcome. Building managers
need to triage and assign it, and technicians need to record progress and
resolution without exposing internal notes to residents. The flagship Release
scenario spans the report, visible floor-map marker, staff handoff, reporter
notifications, and confirmation or reopen. This spec documents the delivered
M4 slice and identifies what still needs implementation or verification.

## Acceptance criteria and current evidence

| Requirement | Delivered behavior and remaining gap |
|---|---|
| [M4-01](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/33): File a request with location, category, priority, description, and bounded photos. | A resident can file for their current leased unit or a common space in that building. Managers can file for their building, but creation attributes the report to the caller; it cannot select a resident reporter. Creation takes a unit, title and description, starts at `Normal`, and has no category. Photos are uploaded separately, one per request, as PNG/JPEG up to 2 MiB each, without a three-photo cap per order. |
| [M4-02](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/34): Follow the specified state machine. | The API supports Submitted -> Triaged -> Assigned -> In Progress -> Resolved -> Closed, cancellation before In Progress, and Resolved -> In Progress for authorized staff. It has no On Hold, Rejected, or Reopened state, and no resident reopen window or reason. The UI offers Cancelled from In Progress, which the API rejects. The floor map includes visible Resolved orders in its open markers; M4 defines Resolved as inactive. |
| [M4-03](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/35): Reject invalid transitions and test allowed and forbidden cases for every role. | The API rejects invalid state changes with 409 `invalid_transition` and stale writes with 409 `concurrent_change`. Existing tests cover representative paths and roles, not a complete role/state matrix. |
| [M4-04](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/36): Configure SLA targets and show deadline risk. | Admins can update per-priority SLA values through the API. Creation uses the Normal target; reprioritization recalculates from submission time. The implementation uses `Urgent` rather than `Emergency`. The queue shows the due date and persisted breach flag, not the due-soon threshold. |
| [M4-05](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/37): Restrict assignment and preserve reassignment history. | Assignment and reassignment require an enabled technician in the same building; category eligibility is not modeled. Assignment writes an audit event, but there is no dedicated status-history entry or old/new assignee pair. |
| [M4-06](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/38): Separate resident-visible comments from private staff notes. | Work-order detail excludes private notes. A separate API requires building-manager, administrator, or assigned-technician access. An integration regression checks resident denial and absence from the detail response. |
| [M4-07](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/39): Keep status history and audit. | Append-only history stores the resulting status, time and user actor where applicable; the detail response exposes only status and time. Audit records lifecycle events, but history does not record explicit prior status or a reason. |
| [M4-08](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/40): Show the technician queue, filters and quick actions. | Technicians see assigned work and can start or resolve it from detail. The queue filters by status and searches titles; it sorts by due date but does not filter by due date or priority. |
| [M4-09](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/41): Notify the reporter on status changes and managers on urgent reports and breaches. | Transitions and auto-close enqueue reporter notices without note text. Submission notifies managers and admins regardless of priority; new requests are always Normal. The high-priority submission path and notification delivery at each Release scenario step are not verified. |
| [M4-10](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/42): Flag SLA breaches and notify exactly once per breach. | The job marks a breach, records audit, and keys manager/admin notices by work order, due time, and recipient. Existing job coverage checks repeat-run notification counts, not every recipient and breach/reset case. |
| [M4-11](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/43): Auto-close after seven days without reopening. | The job closes resolved orders whose `autoCloseAt` has passed. The policy defaults to 72 hours, not seven days. The test sets an already-due timestamp and checks closure and repeat-run behavior; it does not prove seven-day timing. |
| [M4-12](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/44): Accessible Kanban (recommended). | The delivered queue is a table with detail actions, not a Kanban board. |
| [M4-13](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/45): Reporter confirms resolution and may rate it (recommended). | The reporter can close a resolved request. There is no rating field or action. |
| [M4-14](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/46): Labor and parts (optional). | Not part of the delivered slice. |

## API contract

See the [versioned OpenAPI document](../openapi/v1.json) and
[work-order controller](../../backend/Modules/Maintenance/WorkOrdersController.cs).
The following paths are relative to `/api/v1`:

| Surface | Contract at the reviewed revision |
|---|---|
| `GET/POST /work-orders`, `GET /work-orders/{id}` | Paginated, caller-scoped list; `buildingId`, `status`, `search`, and `sort` (`newest` or `due`). Create takes `unitId`, `title`, and `description`, returning 201 with the new order. Detail returns order, history, public comments, and attachment metadata. Out-of-scope orders are not found. |
| `POST /work-orders/{id}/transitions`, `PUT /work-orders/{id}/assignment` or `/priority` | Take `status`, `technicianId`, or `priority` respectively, plus the latest `version`; return the updated order. The API enforces building scope, staff actions and reporter close; invalid or stale transitions return 409. Assignment and priority are manager/admin operations. |
| `POST /work-orders/{id}/comments`, `GET/POST /work-orders/{id}/internal-notes` | Post `text` to the appropriate channel. Private read is paginated and private read/write require server-side staff authorization. |
| `POST /work-orders/{id}/attachments`, `GET /work-orders/{id}/attachments/{attachmentId}` | Upload a multipart `file`; download rechecks order visibility and attachment membership. The API validates PNG/JPEG signatures, does not trust the original filename, and returns ID and content type on upload. |
| `GET /settings/sla`, `PUT /settings/sla/{priority}` | Admin-only policy lookup/update. Update takes `hours` and `autoCloseHours`. |
| `GET /buildings/{id}/map`, `GET /notifications` | The map reports caller-visible open-order unit IDs; the inbox lists only the caller's notifications. |

## Data changes

The original implementation added SQL Server records for work orders, SLA
policies, status history, public comments, internal notes, and attachment
bytes. Orders link a unit and reporter and optionally an assigned technician.
SQL `rowversion` guards concurrent edits; history and audit are protected
against updates and deletes. The worker uses a SQL transaction and lock, and
unique outbox keys constrain duplicate notices. This retrospective adds no
schema, data migration, or runtime changes.

## Test cases

- Existing SQL integration coverage: [lifecycle and scheduler cases](../../backend.Tests/ApiTests.cs)
  cover the main happy path, staff-note isolation, stale writes, an invalid
  transition, and repeat-run job behavior. [Domain tests](../../backend.Tests/DomainTests.cs)
  exercise selected state pairs without roles.
- Existing [component coverage](../../frontend/src/workflows.test.tsx) checks
  a mocked resident close and that the UI does not fetch staff notes. It does
  not replace the API privacy checks or a Release browser run.
- Still needed: test the full allowed/forbidden role matrix, photo boundaries,
  SLA thresholds and recipient deduplication, and the seven-day reopen/close
  boundaries. Run Scenario A on Release with distinct reporter, manager, and
  technician sessions; verify the map, notes privacy, attachments, and each
  notification as well as close, reopen, and escalation paths.

## Open questions

Agree on how to migrate existing `Urgent` values and already scheduled
auto-close timestamps before changing those contracts. Keep the M4 cards
open until the behavior and Release verification are supported by evidence.

## Preview update

At [`d51a43c`](https://github.com/andrewsipes/CLTeam_BuildingOperations/commit/d51a43c592cbb85715ada8112d7f704e173d6b95),
[#278](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/278) extends
the lifecycle and permissions, and
[#282](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/282)
adds `/work-orders/{id}` in the UI, preserving legacy repair bookmarks,
building context and inbox navigation. These are Preview changes, not
Release acceptance evidence.

| Requirements | Change from the historical baseline |
|---|---|
| M4-01 | Staff can submit for an eligible resident, with server-side scope checks. Create accepts optional `reportedBy` and `categoryId` and rejects disabled categories. Creation still starts at `Normal`; uploads remain separate PNG/JPEG requests capped at 2 MiB per file, with no three-photo cap per order. |
| M4-02–03, M4-05 | Assigned technicians can hold, resume and resolve work. Staff can reject before work starts (stored as `Cancelled`). The reporter can reopen from Resolved to `InProgress` within seven days; detail exposes `canReopen` and `reopenUntil`. There is no distinct `Reopened` state or transition-reason payload. Full per-role transition coverage is not established. Resolved orders still appear in the map's open markers. |
| M4-06–09 | Explicit role-based actions replace the generic status picker. Staff-note authorization remains server-side; rejection, reopen and close have specific audit events. [#280](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/280) improves inbox delivery visibility and read-state controls, not proof of delivery at each M4 scenario step. Existing history and queue-filter gaps still apply. |
| M4-11, M4-13 | Auto-close waits at least seven days, including existing three-day deadlines, and can wait longer if configured. The reporter can confirm or reopen; no rating is credited. |

[WorkOrderActionTests](../../backend.Tests/WorkOrderActionTests.cs) cover
rejection, expired reopen, reporter-only confirmation, and a single
auto-close history entry and notification after repeated job runs. See
[PermissionTests](../../backend.Tests/PermissionTests.cs) for on-behalf
intake and assigned execution, and [App tests](../../frontend/src/App.test.tsx)
for routing regressions. The #282 browser smoke used a synthetic API;
it does not establish Scenario A against Release, real role sessions, or
SQL. Remaining evidence includes the complete role matrix, upload limits,
SLA indicators and notification recipients, and the deployed scenario.
