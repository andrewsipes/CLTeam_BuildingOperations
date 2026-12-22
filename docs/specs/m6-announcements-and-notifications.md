# Feature spec: M6 announcements and notifications (retrospective)

- Requirements: [M6 (#14)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/14),
  [M6-04 (#62)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/62).
  Baseline and implementation: [feature-spec index](README.md).
- Evidence: [communications API](../../backend/Modules/Communications/CommunicationsController.cs),
  [delivery worker](../../backend/Shared/ScheduledOperations.cs).

## BE-C08 reliability update (2026-12-22)

[BE-C08](be-c08-scheduled-jobs.md) retains publication at/beyond PublishAt
but strictly before ExpiresAt, expiry at ExpiresAt, withdrawal exclusion,
audience scope and existing outbox/inbox identity. A missed live interval
expires without sending stale publication. Delivery continues in batches
of 500 inside the job transaction; retries drain pending rows without
duplicate inbox IDs. Committed counts/timestamps supplement existing
process-local health and failure evidence. There is no external transport,
new endpoint, schema change or durable cluster-wide run-history table.

## Problem and scope

Building staff need to share targeted notices. Users need a personal inbox
to see repair, lease, billing, announcement, and reading events without
seeing another user's notifications.

## Acceptance criteria and current evidence

- **M6-01–03:** Scoped staff schedule, edit, and withdraw announcements.
  Publication and expiry use the scheduled worker. Audience selection
  uses building, floor, and role; changing a published audience requires a
  new notice. The implementation's publish/expire/withdraw behavior is
  not the full Draft-to-Archived lifecycle; verify the full list-filter
  requirements separately.
- **M6-04–05:** Preview has a paginated personal inbox, unread badge,
  individual read/unread and mark-all-read. Notifications link to
  relevant areas. Meter-reading notifications go to other eligible
  managers and administrators, not the actor. The transactional outbox
  and unique keys support retry-safe in-app delivery. Verify each required
  trigger and recipient policy separately; an inbox test alone cannot
  prove delivery on all business changes.
- **M6-06–08:** Category preferences, aggregated seen counts, and
  external email/SMS are not credited here.

## API contract

Under `/api/v1`, `/announcements` supports scoped listing and
creation; `/announcements/{id}` supports updates and withdrawal.
`GET /notifications` returns a paginated caller-owned history;
`GET /notifications/unread-count` returns `{ count }`. The API exposes
`POST /notifications/{id}/read`, `/notifications/{id}/unread`, and
`/notifications/read-all`. See [OpenAPI](../openapi/v1.json).

**2026-12-08, BE-C05:** Creating or editing an announcement with an invalid
publication/expiry interval returns `422`. Editing a notice already marked
expired or withdrawn returns `409`. Both use the existing
`invalid_announcement` problem code; unrecognized audience values remain
`400`. No lifecycle or audience rules changed.

## Data changes

**2026-12-22, DB-C05:** the additive `NotificationQueueIndexes` migration replaces
the account-only inbox index with a covering `(UserAccountId ASC, At DESC, Id ASC)`
index, and the full DeliveredAt outbox index with a covering `(CreatedAt, Id)`
index filtered to pending deliveries. See the [ten-pattern indexing note,
paired actual plans and round-trip tests](../architecture/index-tuning.md).
No M6 routes, payloads, counts, recipient predicates, read-state semantics,
worker batches/locks, unique deduplication key or retained row changes.
The worker's same-CreatedAt tie order remains unspecified. Existing end-to-end
event-policy acceptance boundaries above still apply.

SQL Server stores announcement scope and timestamps, outbox messages,
and recipient-specific notification/read state. The inbox changes in
[#280](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/280)
reuse this storage without a migration. The backfill changes no data.

## Test cases

[ApiTests](../../backend.Tests/ApiTests.cs) cover pagination, private read
actions, meter-reading recipients, and repeat-run audience handling.
[LifecycleTests](../../backend.Tests/LifecycleTests.cs) cover withdrawal and
published edits without duplicate delivery. [#280](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/280)
records inbox rendering and hosted checks; [#282](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/282)
checks navigation against a synthetic API. These do not replace deployed
verification for all event types and recipients.
