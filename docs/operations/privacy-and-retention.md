# SEC-13: Privacy, retention, and erasure design

[SEC-13 (#139)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/139)
applies to the capstone's synthetic-data environments. It is not approval to
collect or process real resident data and does not implement a retention worker,
data export, or erasure endpoint.

## Synthetic data only

Use the [versioned seed and test fixtures](../architecture/migrations-and-seed.md)
or explicitly fictional data in setup, forms, uploads, tests, exports, issue
evidence, and screenshots. Use `example.invalid` and reserved fictional phone
numbers. Do not copy real address books, leases, resident photos, payment
details or production backups into this project. A demo identity may be an
authorized operator's sign-in; keep credentials and identity-provider tokens out
of evidence, and never use a real person as a resident fixture. Payments are
simulated, and stored contacts are not delivery destinations.

## Inventory and purpose

The [data dictionary](../architecture/data-dictionary.md) is the authoritative
column and constraint inventory. This table groups fields by purpose and
includes indirect identifiers: a unit, timestamp or GUID can identify someone
when joined to other records. A generated ID is not a guarantee of anonymity.

| Fields or records | Purpose and handling |
| --- | --- |
| `People.Id`, `DisplayName`, `Email`, `Phone`, `BuildingId`, `DeletedAt` | Identify a contact, display and reconcile their name and contact details, scope management, and exclude logically deleted contacts from operational selection. Email and phone are contact fields, not login identifiers. |
| `Accounts.Id`, `PersonId`, `ObjectId`, `Enabled`; `Roles.UserAccountId`, `Role`, `BuildingId` | Link a person to an app and optional Entra identity; authorize a role in the correct building; disable access without destroying historic references. |
| `LocalCredentials.UserAccountId`, `UserName`, `NormalizedUserName`, `PasswordHash`, `FailedAttempts`, `LockedUntil`; `Sessions.Id`, `UserAccountId`, `CreatedAt`, `LastSeenAt`, `ExpiresAt`, `RevokedAt` | Authenticate local fixtures, apply lockouts, and enforce revocable session lifetimes. Login material and session identifiers are not returned in resident contact data. Cookie and key custody follow [secrets and identity](secrets-and-identity.md). |
| `DashboardPreferences.UserAccountId`, `LayoutJson`; `Notifications.UserAccountId`, `Kind`, `ResourceId`, `At`, `Read`; `Outbox.RecipientId`, `Key`, `Kind`, `ResourceId`, `CreatedAt`, `DeliveredAt` | Restore personal presentation settings, route messages to the right account and resource, and track delivery, deduplication, and read status. |
| `Buildings.Name`, `Address`, `Contact`; `Floors.Name`, `Number`; `Units.Number`, location and `UnavailableReason` | Locate a property, unit or service contact and explain operational restrictions to authorized staff. A full address or a joined building/floor/unit identifies a residence; the reason is not a place for personal information. |
| `Households.Id`, `Name`, `BuildingId`; `Members.HouseholdId`, `PersonId`, `From`, `Until`; `Ownerships.UnitId`, `PersonId`, `From`, `Until` | Represent who belongs to or owns a housing record and when the relationship is effective. Household names can contain personal identifiers. |
| `LeaseDrafts` / `Leases` unit, household, dates, predecessor and lifecycle fields; rent, currency, deposit, notes and termination reason; `Occupancies.LeaseId`, `From`, `Until` | Record contractual obligations and occupancy dates, including renewal and ending. Notes and reasons are staff operational text, not general resident contact data. Do not enter real names or sensitive details into free text. |
| `LeaseDocuments.LeaseId`, `UploadedBy`, `UploadedAt`, `Content` | Keep a synthetic lease's original attached PDF and identify which scoped manager attached it and when. No client filename is stored. |
| `WorkOrders.ReportedBy`, `TechnicianId`, `BuildingId`, `UnitId`, `Title`, `Description`, status and timing; `History.ActorId`, `At`, `Status`; `Comments.AuthorId`, `Text`, `At`; `Notes.AuthorId`, `Text`, `At`; `Attachments.UploadedBy`, `WorkOrderId`, `ContentType`, `Content` | Track a repair, its location, responsibility, chronology and supporting material. Residents receive only their authorized repair data and public comments, not staff notes. Synthetic photos must not carry real people, addresses, or location metadata. |
| `Meters` unit/building and serial; `Readings` meter, date and value; `ReadingCorrections` effective value, time, actor and reason; `BillingRuns` building/utility/period and allocation inputs; `Statements`, `StatementLines`, `Payments` lease/statement links, amounts, dates and payment reference | Attribute consumption, charges and simulated payments to the correct residence, preserve reconciliation and correction history. These are potentially identifying even without a name. Never enter real payment instruments or identifiers. |
| `Announcements` building, floor, target role, title/body and publication dates; `Audit` actor/building/resource IDs, type/action/outcome, UTC time, correlation ID and bounded changes | Scope messages and preserve accountability. Keep message text synthetic. Audit omits or masks contact/free text and uses a restricted projection; historical account IDs still link to subjects. |
| SQL volumes, backups, logs, exported files, screenshots and CI artifacts | Secondary copies used for recovery, diagnostics, review or reporting. Authorized application access does not follow a downloaded file. Treat copies as at least as sensitive as their source; do not capture sessions, secrets, or real personal data. |

## Lease attachment retention

M3-08 lease attachments contain synthetic PDF bytes and their lease, uploader,
and upload time. No client filename is stored. The PDF follows the lease's
retention and backup controls; there is no individual delete or replacement
path. Downloaded copies remain the recipient's responsibility. The project
does not approve uploading real signed leases or infer erasure from the
contact-deletion workflow.

## Resident self-access

The existing **My profile & access** widget on the dashboard shows a resident
their stored name, email and phone, alongside their existing role grants. The
read-only `GET /api/v1/me/profile` derives the person solely from the current
enabled account; no selection by person, building or account ID is supported.
The dashboard sends its expected account ID as a precondition, not a lookup
key. A mismatch returns `403` without sending any contact details.
Its response contains only those three contact fields and is `no-store`.
The browser does not place them in the workspace read cache or browser storage.
The widget hides contacts on tab hiding and clears them before rechecking
the current account on tab return, dashboard refresh, or a session-change
notification from another tab. If `BroadcastChannel` is unavailable, the
widget hides contacts on window blur and rechecks on focus. Uncached account
checks around the server-bound contact request must both match the workspace
account before rendering.
Cross-tab notifications contain no account, token or contact data.
Anonymous, unmapped, disabled or deleted accounts cannot use self-access.
Building/user directories and staff notes retain their existing restrictions.
Lease, statement and repair data remain in their normal scoped views; this
widget is not a full data-access export or a contact-editing interface.

## Retention for synthetic environments

| Copy or category | Retention and disposal trigger | Responsible operator |
| --- | --- | --- |
| Disposable test SQL, keys, containers and transient output | Retain only for the run and its teardown. If cleanup fails, the run owner removes just the identified disposable resources after diagnosis. | Test runner/engineer |
| Shared demo contacts, operational records, simulated billing, audit, messages, uploads and persistent volumes | Retain while the named environment is needed for demo or assessment, including across restart and upgrade. When retired, the owner confirms the project and any needed evidence, then retires that environment's data and keys; do not reset retained stacks during routine testing or migration. | Environment owner |
| Sessions and credential material | Enforce the configured idle and absolute deadlines and revoke on logout or account disable; access expiry is not row deletion. Keep demo authentication material only while needed for the environment and retire its storage with the environment. | Identity/environment owner |
| Backups, downloaded reports, local diagnostics and screenshots | Create only for a stated recovery, investigation or review purpose; delete working copies once that purpose ends. Recovery media retained for the demo expires no later than its retirement, unless explicitly retained for a named assessment purpose. Scan published evidence for identifiers or secrets before publishing. | Copy owner, with environment owner for backups |
| Approved synthetic evidence in project history and hosted artifacts | Keep only the minimal reviewed evidence needed for the assessment. CI and registry copies follow the configured service retention; the publisher must verify those settings and arrange removal of any early-expiry copy outside its control. Do not rely on deleting a branch to remove copies or Git history. | Repository/release owner |

These are lifecycle rules, not claims about automated scrubbing, configured
hosted retention, or an applicable legal retention period. Real-data operation
requires explicit approval and a separately verified retention schedule, lawful
basis, backup/copy controls and an owned request workflow.

## Erasure and anonymization design

Logical contact deletion disables access and revokes sessions but retains
contact values and relationship/history rows. It is **not erasure**. Before any
future erasure action, verify the requester's authority, inventory the subject
and copies, identify shared records, and record applicable holds or retention
obligations. Do not run this design against a live or retained environment.

1. Revoke sessions and disable the account. In an approved future change,
   remove unnecessary preferences, credentials and provider linkage while
   retaining stable internal reference rows where history still depends on
   them. Any required replacement identifier must not permit sign-in or
   re-link to the original identity.
2. Replace names and contact values in mutable records with non-identifying
   placeholders satisfying the schema. Review notes, household labels, photos
   and other mixed-subject content separately; replacing one contact alone
   does not remove indirect identifiers. Share or restrict only what the
   remaining operational purpose requires.
3. Keep issued statement amounts, dates, allocations, payments, correction
   chains and stable references intact. Do not bypass the
   [append-only controls](../architecture/audit-capture.md) or rewrite audit
   entries. Historical names resolved from current contacts
   should resolve to the replacement label. If identifying details remain in
   immutable fields, restrict access and record the reason and applicable
   expiry; do not claim those records are anonymous merely because a name
   changed.
4. Track secondary copies and their expiry. Restrict pending-expiry backups
   and replay approved removals before any restored system is exposed. Verify
   no sign-in or contact disclosure remains, financial totals and references
   still reconcile, audit protections hold, and secondary copies are disposed
   of or explicitly accounted for. Validate first on isolated fixtures.
