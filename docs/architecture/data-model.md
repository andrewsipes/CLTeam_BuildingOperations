# M1-M7 relational data model

## PX-01 authorized read paths (2026-12-29)

Optional list predicates/sorts now execute in the existing SQL read models
for Units, People, Meters, Tariffs, BillingRuns and Statements before filtered
count/Skip/Take. Statement balances retain independent adjustment/payment sums;
metadata units use an existence query over authorized historical statements.
Meter utility metadata shares the list's editor/resident-unit scope; tariff
utilities retain building-reader scope. The complete map read remains separate
from paged inventory. See the [query contract](../specs/px-01-server-list-queries.md)
and [physical-path assessment](index-tuning.md#px-01-read-path-amendment-2026-12-29).

No table, column, relationship, ERD cardinality, EF model/migration/snapshot,
normalization/embedding decision, stored balance or transaction/pooling
boundary changes. Filters and scope are application query rules, not new SQL
constraints or row-level security. Existing ERDs remain accurate.

## Selected M5 prerequisites (2026-12-22)

The current model has 36 application tables. `StatementAdjustments` is a
normalized append-only child, not an update to issued charges. Its restrictive
FKs reference Statements and Accounts; unlike Payments.ActorId, its ActorId is
a SQL FK. Balance = issued Total + signed adjustments - payments; no mutable
balance, payment-provider payload or embedded adjustment JSON is stored.
The 2026-12-23 statement-list projection exposes that same derived balance and
the original BillingRuns.IssuedAt through its existing FK; no ERD, column,
constraint or transaction-boundary change is needed for the date/balance UI.
Building PaymentDueDays defaults to 30. BillingRun InputFingerprint retains
the normalized expense/due-date retry identity; individual named expense labels
and allocated values are frozen StatementLines, not a new expense catalog.
These snapshots deliberately do not promise complete calculation provenance.

PaymentDate/Method/Reference are nullable solely for unknown retained history.
New manager input requires them; a resident fake-provider abstraction supplies
them without external calls. SQL enforces all-or-none nonblank metadata;
scope, future-date validation, overpayment and cross-row nonnegative adjusted
charges are application rules under statement locking. Adjustments and payments
are independently aggregated in the reconciliation view to prevent fanout.
Original view/TVF household and building identities remain authoritative.
See the [dictionary](data-dictionary.md), [transaction boundaries](sql-transactions-and-pooling.md)
and [migration notes](migrations-and-seed.md).

## DB-C06 programmable reporting (2026-12-22)

The [programmable-object contract and tests](programmable-data-objects.md)
add a nonmaterialized statement-balance view and two inline table-valued
functions for building reconciliation and due-date evaluation. They read the
existing Statements -> BillingRuns relationship and aggregate Payments by
StatementId. Stored statement UnitId/HouseholdId are retained; current leases
and unit archival do not rewrite financial history. No new table, relationship,
index, EF entity/snapshot, stored balance, or ERD cardinality is introduced.
The existing hybrid payment audit trigger supplies the trigger requirement.
Backend domain rules, caller authorization and transaction/pooling boundaries
remain unchanged. A building argument is not SQL row-level security.

## DB-C05 physical access paths (2026-12-22)

The [indexing note and paired actual plans](index-tuning.md) document ten real
query patterns and two measured replacements. Notifications use
`(UserAccountId ASC, At DESC, Id ASC)` including Kind, ResourceId, Read and
Version instead of the narrower account-only index. Outbox uses
`(CreatedAt, Id)` including Key, Kind, ResourceId, RecipientId, DeliveredAt
and Version, filtered to `DeliveredAt IS NULL`, instead of the full
DeliveredAt index. Unique outbox Key, all PKs/FKs/checks and lease/building
PK-lock protocols remain unchanged. The forward migration changes no row,
table, column, ERD cardinality, ownership, normalization or retained-history
boundary. Only the two measured query shapes have performance evidence.

## M2-04 reversible removal amendment (2026-12-21)

Units now retain nullable `DeletedAt` rather than physically deleting rows
with completed history. Every existing FK keeps the original identity.
Active inventory/map/selection/dashboard/future-billing queries filter the
marker; historical lease, ownership, occupancy, statement and repair joins
deliberately do not. `includeArchived` is explicit inventory/history discovery,
not broader authorization. Restore reuses the same row and can place it on
another floor in the same authorized building without reviving child states.
The model adds one nullable column; table and relationship counts do not change.

SQL additionally fixes LayoutFeature Kind 0/1 dimensions to 90 by 80.
Application guards cover legacy common-area aliases and serialize archival
against lease, ownership, meter, work-order and availability writers using
the existing unit PK lock. Archive/restore reuse post-commit cache invalidation
and audit records. No global query filter, new service or history purge is used.

Requirement: [DB-C02 (#109)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/109).
Reviewed 2026-12-09 against `preview` at
`1ad9bb440b74dcd7bd2741458db3f35855b49a1f`; `main` was checked at
`aab77de6d2835ee912275f60838b47f1be38e484`.
DB-C03 subsequently updates the constraints and enforcement boundaries below;
see [integrity evidence and validation](data-integrity.md).

## Scope and sources

**M2-04 floor-draft access pattern (2026-12-21):** the additive batch writer
uses the existing Buildings lock and floor-scoped Units/LayoutFeatures rows.
One transaction validates final geometry, persists changed rows, checks each
rowversion, writes existing Audit entries and invalidates the shared cache
after commit. This permits swaps without temporary overlapping persisted states.
The draft is transient client memory, not a document/table or per-user layout.
No table, column, index, FK, ERD cardinality, migration or normalization change.
Overlap remains an application invariant, not a SQL exclusion constraint.
Staged unit deletion reuses the inventory history guard and existing restrictive
FKs. Building then ordered unit locks serialize the batch with lease creation;
the same unit guard is used by legacy inventory deletion. No history is cascaded.

This is the implemented SQL Server model, not a proposed NoSQL design or a
claim that every M1-M7 feature has release acceptance. The 36 application
tables are covered below and in the [column-level data dictionary](data-dictionary.md).
EF's `__EFMigrationsHistory` is infrastructure bookkeeping, not a domain entity.

**M2-04 shared-layout extension (2026-12-20):** `FloorLayoutFeatures` adds
`LayoutFeatures` (11 columns including Id/Version), without changing existing
records. A composite `(FloorId, BuildingId)` FK references Floors, with restricted
deletion. Structural features have no lease, occupancy, ownership or billing
relationships. Existing Units remain the operational/billable geometry.
The geometry cache includes features; role-specific status remains a separate
projection. A global Administrator or the target building's explicit manager
can mutate layout, per the final permission clarification. In-map unit creation
reuses Units, its existing floor/building relationships and inventory endpoint;
the follow-up adds no table, column, constraint or persistence technology.
The all-object overlap clarification is application-only: every geometry
writer holds the shared building SQL update lock through comparison, write
and audited commit. Same-floor Units/common areas and all LayoutFeatures
are checked at the existing four-decimal storage scale; touching edges are
allowed. The lock also serializes concurrent inserts into an empty floor.
No migration, index, relationship or SQL exclusion constraint is introduced.
Privileged direct SQL writes remain outside this application invariant.
The subsequent `RemoveDoorLayoutFeatures` migration removes only rows with
retired Kind 2 and changes the allowed values to 0, 1, 3 and 4. Other feature
IDs, rows and relationships are unchanged. Downgrading restores the former
constraint but cannot recreate intentionally removed door data.
DB-C02 introduced documentation only. The DB-C03 constraint migration retains
the same 33 tables and 223 columns; it does not deploy or repair existing data.

**M2-01 extension (2026-12-13):** `PropertyInventory` adds `Buildings.Contact`,
`Buildings.Status`, `Units.Type` and `Units.Rooms`: **33 tables, 227 columns**.
The inventory remains relational; common areas reuse Units. The existing FK
graph and deliberate scope denormalization are unchanged. New SQL checks bound
type/rooms; the subsequent `BuildingStatusOptions` migration restricts building
status to Active/Inactive strings and defaults new rows to Active. Status is
not duplicated occupancy/repair state. Existing records keep unknown unit
attributes null. See the [dated M2 spec](../specs/m2-properties-and-floor-maps.md#m2-01-inventory-extension-2026-12-13)
and updated dictionary for migration/API defaults and application-only rules.

**M1-03 extension (2026-12-14):** `PersonContacts` adds required bounded
`People.Email` and `People.Phone`: **33 tables, 229 columns**. Contact data
belongs to the person, not their optional account or role assignments.
Shared names, email addresses and phone numbers are allowed; they are not login
keys. Existing account uniqueness and role scope remain unchanged. SQL rejects
null/space-only contacts; MVC additionally validates required input, lengths
and email/phone format. Contact edits use the person's rowversion, including
unchanged submissions, and redact contact values from audit changes.
The migration backfills this synthetic demonstration project's old rows with
deterministic `example.invalid` addresses and reserved fictional phone numbers,
not inferred real contact details. See [migration/seed rules](migrations-and-seed.md#m1-03-required-person-contacts-2026-12-14).

The selected-contact directory derives overlapping Management/Residents groups
from existing account roles, recorded `UnitOwnership` and `HouseholdMember`
rows. Directory flags and the optional account summary are read projections,
not columns, roles or current-occupancy assertions. See the [directory contract](../specs/m1-identity-and-sessions.md#m1-03-selected-contact-administration-2026-12-15).

**M1-03 deletion follow-up (2026-12-15):** `PersonDeletion` adds nullable
`People.DeletedAt`: **33 tables, 230 columns**. This row-owned lifecycle marker
removes the contact from active selectors without deleting its FK graph or
duplicating history. Deletion disables the optional account and revokes sessions
in the same application transaction; person/account rowversions prevent stale
writes. Deletion and account provisioning/invitation serialize on the same
contact-row update lock through commit. Self-deletion, new relationship/provisioning attempts and reactivation
are blocked by application rules, not new SQL constraints. No global query
filter is installed: historical ownership, household, repair and financial
joins must still resolve retained people. Existing rows default to active null;
repeat seeds preserve deletion and account status. ADR 002's relational boundary
and ADR 006's API-owned authorization remain unchanged; neither is newly accepted.

**M3-03 extension (2026-12-15):** `LeaseDrafts` adds a table with seven
columns (34 tables, 237 columns). Drafts are isolated from effective-lease
queries. During activation the transaction replaces a draft with a lease
using the same ID. The migration adds no values to existing leases.

The lifecycle migration adds nullable terms and predecessor IDs to both
tables, a cancellation timestamp on drafts, and original end and reason on
leases (34 tables, 248 columns relative to the 237-column activation
baseline). Predecessor FKs are restrictive and preserve lineage without
copying prior terms. `Until` remains the only effective end for overlap,
access, and billing. No rows are backfilled or copied into financial records.

Scheduled ending adds nullable `Leases.EndedAt` (249 columns relative to
that same baseline) and a filtered worker index. It records processing
time, not a second effective date, and leaves historical terms intact.
`LeaseDrafts.ContinueMemberships` adds one column for explicit renewal opt-in
(250 columns relative to the same baseline). Continued memberships are new
periods in the existing membership table, not copied people or duplicated lease state.

**M2-02 extension (2026-12-15):** `UnitAvailability` adds nullable
`Units.UnavailableReason`: **34 application tables, 238 columns**. Null
means available; a bounded nonblank reason is the single stored manual
Unavailable marker. No boolean, derived occupancy, repair state or severity
is duplicated in SQL. Existing relationships/indexes are unchanged.
Map occupancy joins effective Occupancies and noncancelled effective Leases;
repair state joins only caller-visible active WorkOrders. A scoped manager
changes the marker with the unit's rowversion; text is private and audit-redacted.
It is a display state, not an access/lease/billing switch.

**M4-02 manager override (2026-12-15):** no SQL/model change. The exact
building manager may choose any different defined WorkStatus and change
terminal priority. Existing WorkOrders version, History, Audit and Outbox
retain their relationships and atomic-write semantics. Assigned requires an
eligible technician. Resolution/deadline fields reflect the current lifecycle;
priority edits do not restart the original resolved window. This does not
alter the derived-status rules above or lease/access/billing ownership.

Authoritative sources:

- [Entities](../../backend/Shared/Entities.cs): business fields and enums.
- [OperationsDbContext](../../backend/Shared/OperationsDbContext.cs): relationships,
  uniqueness, checks, precision, and write guards.
- [EF model snapshot](../../backend/Migrations/OperationsDbContextModelSnapshot.cs)
  and [migrations](../../backend/Migrations): SQL types, physical names, indexes,
  and additional triggers.
- [Database ADR 002](../adr/002-database-engine-and-hosting.md) and
  [audit ADR 007](../adr/007-structured-audit-records.md): existing decisions,
  both still Proposed. This document does not accept them.
- [M1-M7 specs](../specs/README.md), including the later
  [audit-capture](../specs/m7-01-audit-records.md) and
  [audit-viewer](../specs/m7-03-audit-viewer.md) updates.

Preview includes the dashboard preference and structured-audit migrations
that are not in the checked main revision, plus the audit dropdowns from
PR #303. Reuse those changes; do not model main's older audit fields as current.
There were no open PRs at the check. After engineer-approved GitHub authorization,
all 249 items on the
[project board](https://github.com/users/andrewsipes/projects/5) were retrieved.
Its DB-C02 item matches issue #109 and the engineer-supplied DB-C02/PDF excerpts;
the full PDF was not independently read. The broader C4/component/deployment/
sequence diagram requirement (ARC-06) and six-ADR requirement (ARC-07) remain
separate work items, not completion claims for this data-model submission.

### Requirement traceability and conceptual-model flexibility

The PDF excerpts below were supplied by the engineer; no source PDF is checked
into this checkout. Page references describe that supplied evidence, not a claim
that the full PDF was independently retrieved.

| Supplied requirement | Evidence in this submission |
|---|---|
| Page 33: "An ERD (SQL) or a document model with access patterns (NoSQL) covering M1–M7" | SQL Server is the existing choice. The three ERDs below cover every application table; the module matrix ties each of M1-M7 to storage and access paths. A NoSQL alternative model is not required for this SQL submission. |
| Page 33: "plus a data dictionary." | The companion [dictionary](data-dictionary.md) describes all persisted columns, types, nullability, keys and integrity boundaries. |
| Page 33: "Normalize to 3NF where appropriate" | The normal-form review below explains entity separation and functional dependencies rather than assuming that a GUID primary key proves normalization. |
| Page 33: "document every deliberate denormalization or embedding decision." | The exception register records affected fields, purpose, consistency owner and trade-off, including snapshots, repeated scope, JSON and binary storage. |
| Page 33: diagrams and dictionary in `docs/architecture` | Both deliverables are in this directory and linked from the root README. |
| Section 4.10, page 23: conceptual model is a starting point; entities may be added, split or renamed while covering M1-M7 | The mapping below explains the implemented decomposition. Physical SQL names and actual relationships take precedence over copying conceptual entity names. |

| Conceptual responsibility | Implemented representation and reason |
|---|---|
| Identity and role | `People`, `Accounts`, `LocalCredentials`, `Sessions`, `Roles`: separate a person and contact data from login identity, credential lifecycle, revocation and additive building-scoped grants. |
| Property and occupancy | `Buildings`, `Floors`, `Units`, `Households`, `Members`, `Ownerships`, `LeaseDrafts`, `Leases`, `Occupancies`: distinguish inventory, draft terms, dated associations, contractual dates and actual occupancy. |
| Maintenance request and history | `WorkOrders`, `SlaPolicies`, `ConfigurationEntries`, `History`, `Comments`, `Notes`, `Attachments`: isolate policy/configuration, repeated child records and private versus public content. |
| Utilities and financial history | `Meters`, `Readings`, `ReadingCorrections`, `Tariffs`, `BillingRuns`, `Statements`, `StatementLines`, `StatementAdjustments`, `Payments`: preserve original measurements, correction history, issued charges and reasoned adjustments without mutable balance copies. |
| Communication and reporting | `Announcements`, `Outbox`, `Notifications`, `Audit`, `DashboardPreferences`: distinguish publication, retry-safe delivery, recipient state, immutable evidence and account-owned layout. Reports remain authorized projections. |

## Module coverage and access patterns

M2-07 (2026-12-21) adds read projections across the existing unit, lease,
membership, ownership, occupancy, repair, meter/correction, statement/run and
payment relationships. `UnitDetailsController` scopes the exact building/unit
before domain filtering and bounded SQL pagination. History combines recorded
periods; it is not a new audit store. Latest corrections and paid totals are
computed, not persisted copies. Existing FK/date/unique indexes support the
queries; no new covering-index or load-performance claim is made. There is no
schema, key, relationship, ERD, SQL constraint or migration change.

All queries below run behind backend role/resource authorization. Foreign
keys establish existence, not permission. Indexes listed are existing, not
claims that every predicate has a covering index or measured performance.

| Module | Stored model | Principal access patterns and existing support |
|---|---|---|
| M1 identity/access | People, Accounts, LocalCredentials, Sessions, Roles; DashboardPreferences also serves M7 | Resolve unique `ObjectId` or normalized local username; join account/person; load additive building grants; look up session by PK and account/revocation index; load one caller-owned layout by account PK. |
| M2 properties/maps | Buildings, Floors, Units | List authorized buildings with contact and Active/Inactive status, floors by building/level and units/common areas by building/number with type, m² area and rooms; composite floor/unit relationship preserves building identity. Read geometry and derive occupancy/repair markers rather than persist duplicate map state. |
| M3 occupancy | Households, Members, Ownerships, LeaseDrafts, Leases, Occupancies, LeaseDocuments; shared People/Units | Join dated membership, lease, occupancy and ownership for history. Managers list drafts by building and activate by ID. The `UnitId, From, Until` lease index supports date reads; the unit guard prevents overlap. A private PDF is looked up by the unique lease FK after checking read scope; lease lists do not load its bytes. |
| M4 maintenance | SlaPolicies, ConfigurationEntries, WorkOrders, History, Comments, Notes, Attachments | Building/status/time queue uses the composite index; technician and reporter have separate FK indexes. Load order children by `WorkOrderId`; enforce private-note/attachment access at the API. Scheduler scans due/auto-close state; no dedicated due-date index is claimed. |
| M5 utilities/finance | Meters, Readings, ReadingCorrections, Tariffs, BillingRuns, Statements, StatementLines, StatementAdjustments, Payments | Unique serial; unique meter/date and filtered meter/period, plus reading/sequence; latest correction per reading; tariff by building/utility/effective date. Building-period and run-unit unique keys support retry-safe issuance. Household history scopes statement reads; payments and adjustments by statement and unique actor/idempotency key. Separate aggregates avoid fanout. |
| M6 communications | Announcements, Outbox, Notifications | Filter announcements by building/time/audience. The worker's creation-time batch uses a covering `(CreatedAt, Id)` index filtered to pending outbox rows; unique outbox key still deduplicates events. Recipient inbox paging uses covering `(UserAccountId ASC, At DESC, Id ASC)`; unread counts use the account prefix and included Read value. Read state remains recipient-owned. See [DB-C05 definitions and actual plans](index-tuning.md). |
| M7 audit/reporting | Audit, DashboardPreferences; aggregates of M2-M6 | Audit building/time index plus entity/actor/action/UTC/search predicates, stable timestamp/ID ordering and SQL pagination/counts. Dropdown options use distinct metadata over the authorized scope. Role dashboards and CSV are projections, not extra financial/audit tables. |

Implementation paths: [access](../../backend/Shared/Access.cs),
[properties](../../backend/Modules/Properties/PropertiesController.cs),
[occupancy](../../backend/Modules/Occupancy/OccupancyController.cs),
[maintenance](../../backend/Modules/Maintenance/WorkOrdersController.cs),
[billing](../../backend/Modules/Billing/BillingController.cs),
[communications](../../backend/Modules/Communications/CommunicationsController.cs),
[dashboards](../../backend/Modules/Dashboards/DashboardController.cs), and
[worker](../../backend/Shared/ScheduledOperations.cs).

**ARC-02 payment slice (2026-12-28):** the
[payment SQL adapter](../../backend/Modules/Billing/Adapters/SqlPayments.cs)
now owns the same M5 payment access patterns behind application ports. The
ERD, entity model, dictionary, existing actor/key and statement indexes,
separate aggregates, constraints and normalization are unchanged. No new
query access path or physical-plan claim is introduced; see
[Proposed ADR 012](../adr/012-payment-application-boundary.md).

**M3-06 recipient update (2026-12-17):** expiry reminders join the effective
lease's household membership to enabled accounts, non-deleted people and
the unit building's Resident role. Membership must overlap the remaining
lease interval; current and upcoming tenants qualify, former tenants do not.
The existing manager/admin query is unioned with this audience before
enqueuing one event per lease/account. The worker prefilters reminder
candidates without pending recipients, locks the remaining buildings before
units, and rechecks the date window, recipients and outbox under the guards.
The reminder link resolves `Lease.Id` through the same unit lease-history
authorization rather than deriving scope from the inbox's selected building.
Existing relational tables, indexes,
outbox/inbox storage and transaction boundaries are unchanged; there is no
new tenant list, expiry flag, message-body copy, ERD column or migration.

**BE-C08 scheduler update (2026-12-22):** reminder discovery now orders
distinct pending lease IDs and takes 100 before materialization; recipient
fan-out remains relationship-derived and is not a 100-message limit.
Overdue selection takes 100 candidate statement IDs and rechecks payment
totals under the statement guard shared with the payment API. Auto-close
deduplication includes the existing resolution timestamp, allowing another
notification after a later manager reopen/resolve cycle. The existing
Outbox/Notifications/Audit records remain authoritative committed effects.
Safe run counts/timestamps are log fields; JobHealth is process-local, not
a persisted entity. No ERD, column, index, FK, normalization, embedded payload
or migration change is needed; see [BE-C08](../specs/be-c08-scheduled-jobs.md).

## ERD conventions

GitHub renders these Mermaid ER diagrams directly. They use **physical table
names**; the dictionary maps those names to C# entities. Each diagram shows
keys and decision-relevant fields, not every column. See the dictionary for
all columns, SQL types, nullability, constraints, and soft references.

`||` means exactly one, `o|`/`|o` zero or one, and `o{` zero or many.
Optionality comes from nullable FKs; a unique FK reduces the child side to
zero or one. Lines below represent actual SQL FKs only. Repeated boundary
tables are the same table, not copied stores. A table without a line can
still have application-resolved references; those are listed separately.

### M1-M3: identity, property inventory, and occupancy

```mermaid
erDiagram
    Buildings |o--o{ People : BuildingId
    People ||--o| Accounts : PersonId
    Accounts ||--o| LocalCredentials : UserAccountId
    Accounts ||--o| DashboardPreferences : UserAccountId
    Accounts ||--o{ Sessions : UserAccountId
    Accounts ||--o{ Roles : UserAccountId
    Buildings |o--o{ Roles : BuildingId
    Buildings ||--o{ Floors : BuildingId
    Floors ||--o{ Units : "FloorId_BuildingId"
    Floors ||--o{ LayoutFeatures : "FloorId_BuildingId"
    LayoutFeatures {
        uniqueidentifier Id PK
        uniqueidentifier FloorId FK
        uniqueidentifier BuildingId FK
        int Kind
        string Label
        decimal X
        decimal Y
        decimal Width
        decimal Height
        int QuarterTurns
        rowversion Version
    }
    Buildings |o--o{ Households : BuildingId
    Households ||--o{ Members : HouseholdId
    People ||--o{ Members : PersonId
    People ||--o{ Ownerships : PersonId
    Units ||--o{ Ownerships : UnitId
    Units ||--o{ Leases : UnitId
    Households ||--o{ Leases : HouseholdId
    Units ||--o{ LeaseDrafts : UnitId
    Households ||--o{ LeaseDrafts : HouseholdId
    Leases |o--o{ LeaseDrafts : PreviousLeaseId
    Leases |o--o{ Leases : PreviousLeaseId
    Leases ||--o| Occupancies : LeaseId
    Leases ||--o| LeaseDocuments : LeaseId
    Accounts ||--o{ LeaseDocuments : UploadedBy
    Buildings {
        uuid Id PK
        string Contact
        string Status "Active or Inactive"
    }
    People {
        uuid Id PK
        uuid BuildingId FK "nullable"
        string DisplayName
        string Email "required, not unique"
        string Phone "required, not unique"
        datetimeoffset DeletedAt "nullable, logical deletion"
    }
    Accounts {
        uuid Id PK
        uuid PersonId FK,UK
        uuid ObjectId UK
    }
    LocalCredentials {
        uuid Id PK
        uuid UserAccountId FK,UK
        string NormalizedUserName UK
    }
    Sessions {
        uuid Id PK
        uuid UserAccountId FK
    }
    Roles {
        uuid Id PK
        uuid UserAccountId FK
        uuid BuildingId FK "nullable"
        int Role
    }
    DashboardPreferences {
        uuid UserAccountId PK,FK
        string LayoutJson
    }
    Floors {
        uuid Id PK
        uuid BuildingId FK
        int Number
        string Name "level label"
    }
    Units {
        uuid Id PK
        uuid FloorId FK
        uuid BuildingId FK
        int Type "nullable UnitType"
        int Rooms "nullable"
        decimal Area "square metres"
        bool IsCommonSpace
        string UnavailableReason "nullable, private manual marker"
        datetimeoffset DeletedAt "nullable, removed from active use"
    }
    Households {
        uuid Id PK
        uuid BuildingId FK "nullable"
    }
    Members {
        uuid Id PK
        uuid HouseholdId FK
        uuid PersonId FK
        date From
        date Until "nullable"
    }
    Ownerships {
        uuid Id PK
        uuid UnitId FK
        uuid PersonId FK
        date From
        date Until "nullable"
    }
    LeaseDrafts {
        uuid Id PK
        uuid UnitId FK
        uuid HouseholdId FK
        date From
        date Until
        string Currency "nullable"
        decimal Deposit "nullable"
        string Notes "nullable, manager-only"
        uuid PreviousLeaseId FK "nullable"
        datetime CancelledAt "nullable, UTC"
        bool ContinueMemberships "renewal opt-in"
    }
    Leases {
        uuid Id PK
        uuid UnitId FK
        uuid HouseholdId FK
        date From
        date Until
        string Currency "nullable"
        decimal Deposit "nullable"
        string Notes "nullable, manager-only"
        uuid PreviousLeaseId FK "nullable"
        date OriginalUntil "nullable"
        string TerminationReason "nullable, manager-only"
        datetime EndedAt "nullable, UTC worker timestamp"
    }
    LeaseDocuments {
        uuid Id PK
        uuid LeaseId FK, UK
        uuid UploadedBy FK
        datetimeoffset UploadedAt
        varbinary Content
        rowversion Version
    }
    Occupancies {
        uuid Id PK
        uuid LeaseId FK,UK
        date From
        date Until "nullable"
    }
```

`Units(FloorId, BuildingId)` references `Floors(Id, BuildingId)`, not two
independent FKs. The principal composite alternate key is also established
by the snapshot's `HasPrincipalKey` relationship. `Units.BuildingId` has no
separate direct Buildings FK. Person/household nullable building scope supports
existing global/legacy records; null does not authorize global access.

**M3-02 update (2026-12-14):** ownership remains a normalized unit/person/date
relationship, not a single owner embedded on Units. Multiple owners and
historical/future rows are allowed; no ownership-share column is introduced.
Current resident-unit access now unions effective ownerships with effective
household/lease membership, still requiring the caller's building-scoped Resident
role. Historical ownership reads expose only that resident's rows, not their
co-owners. Manager writes, rowversion concurrency, and audit remain unchanged.
Shared map geometry stays building-wide and contains no ownership names. This
access-pattern update does not add tables, columns, indexes, or SQL constraints.

### M4: maintenance and configuration

```mermaid
erDiagram
    Units ||--o{ WorkOrders : "UnitId_BuildingId"
    Accounts ||--o{ WorkOrders : ReportedBy
    Accounts |o--o{ WorkOrders : TechnicianId
    ConfigurationEntries |o--o{ WorkOrders : CategoryId
    WorkOrders ||--o{ History : WorkOrderId
    WorkOrders ||--o{ Comments : WorkOrderId
    WorkOrders ||--o{ Notes : WorkOrderId
    WorkOrders ||--o{ Attachments : WorkOrderId
    Units {
        uuid Id PK
    }
    Accounts {
        uuid Id PK
    }
    ConfigurationEntries {
        uuid Id PK
        int Kind
        string Name
    }
    SlaPolicies {
        uuid Id PK
        int Priority UK
        int Hours
        int AutoCloseHours
    }
    WorkOrders {
        uuid Id PK
        uuid UnitId FK
        uuid BuildingId FK "composite unit scope"
        uuid ReportedBy FK
        uuid TechnicianId FK "nullable"
        uuid CategoryId FK "nullable"
        int Status
        int Priority
    }
    History {
        uuid Id PK
        uuid WorkOrderId FK
        uuid ActorId "nullable soft reference"
    }
    Comments {
        uuid Id PK
        uuid WorkOrderId FK
        uuid AuthorId "soft reference"
    }
    Notes {
        uuid Id PK
        uuid WorkOrderId FK
        uuid AuthorId "soft reference"
    }
    Attachments {
        uuid Id PK
        uuid WorkOrderId FK
        uuid UploadedBy "soft reference"
    }
```

`SlaPolicies.Priority` is unique but `WorkOrders.Priority` has no FK to it.
The API selects a policy and stores the resulting deadlines on the order.
The category FK verifies row existence; the API additionally requires
`Kind=Category` and an enabled entry.

### M5-M7: finance, communications, and audit

```mermaid
erDiagram
    Buildings ||--o{ Meters : BuildingId
    Units |o--o{ Meters : "UnitId_BuildingId"
    Meters ||--o{ Readings : MeterId
    Readings ||--o{ ReadingCorrections : ReadingId
    Buildings ||--o{ Tariffs : BuildingId
    Buildings ||--o{ BillingRuns : BuildingId
    BillingRuns ||--o{ Statements : BillingRunId
    Units ||--o{ Statements : UnitId
    Households ||--o{ Statements : HouseholdId
    Statements ||--o{ StatementLines : StatementId
    Statements ||--o{ Payments : StatementId
    Statements ||--o{ StatementAdjustments : StatementId
    Accounts ||--o{ StatementAdjustments : ActorId
    Buildings ||--o{ Announcements : BuildingId
    Floors |o--o{ Announcements : "FloorId_BuildingId"
    Accounts ||--o{ Notifications : UserAccountId
    Buildings {
        uuid Id PK
        int PaymentDueDays "default 30"
    }
    Units {
        uuid Id PK
    }
    Households {
        uuid Id PK
    }
    Floors {
        uuid Id PK
    }
    Accounts {
        uuid Id PK
    }
    Meters {
        uuid Id PK
        uuid BuildingId FK
        uuid UnitId FK "nullable shared meter"
        string SerialNumber UK
        string Utility
        string UnitOfMeasure "nullable legacy unknown"
        date InstalledOn "nullable legacy unknown"
        date RetiredOn "nullable active meter"
    }
    Readings {
        uuid Id PK
        uuid MeterId FK
        date Date
        date PeriodFrom "nullable legacy unknown"
        date PeriodUntil "nullable legacy unknown"
        decimal Value
        binary Photo "nullable private PNG/JPEG, max 2 MiB"
        string PhotoContentType "nullable server-derived media type"
    }
    ReadingCorrections {
        uuid Id PK
        uuid ReadingId FK
        int Sequence
        decimal PreviousValue
        decimal Value
    }
    Tariffs {
        uuid Id PK
        uuid BuildingId FK
        string Utility
        date EffectiveFrom
    }
    BillingRuns {
        uuid Id PK
        uuid BuildingId FK
        date From
        date Until
        date DueDate
        string InputFingerprint "nullable legacy retry identity"
    }
    Statements {
        uuid Id PK
        uuid BillingRunId FK
        uuid UnitId FK
        uuid HouseholdId FK
        decimal Total
    }
    StatementLines {
        uuid Id PK
        uuid StatementId FK
        decimal Amount
    }
    Payments {
        uuid Id PK
        uuid StatementId FK
        uuid ActorId "soft reference"
        uuid IdempotencyKey
        date PaymentDate "nullable legacy unknown"
        string Method "nullable legacy unknown"
        string Reference "nullable legacy unknown"
    }
    StatementAdjustments {
        uuid Id PK
        uuid StatementId FK
        uuid ActorId FK
        uuid IdempotencyKey "unique with ActorId"
        decimal Amount "signed two-decimal"
        string Reason
        datetimeoffset At
    }
    Announcements {
        uuid Id PK
        uuid BuildingId FK
        uuid FloorId FK "nullable"
        int TargetRole "nullable"
    }
    Notifications {
        uuid Id PK
        uuid UserAccountId FK
        uuid ResourceId "polymorphic"
    }
    Outbox {
        uuid Id PK
        string Key UK
        uuid RecipientId "soft reference"
        uuid ResourceId "polymorphic"
    }
    Audit {
        uuid Id PK
        uuid ActorId "nullable soft reference"
        uuid BuildingId "nullable soft reference"
        uuid ResourceId "polymorphic"
        string EntityType
        string ChangesJson
        string CorrelationId
    }
```

### Application-only references and integrity boundaries

These are deliberately **not drawn as SQL FKs**. Naming a column `...Id`
does not make it database-enforced.

| Source | Logical target / access rule | Enforcement and limitation |
|---|---|---|
| `History.ActorId`, `Comments.AuthorId`, `Notes.AuthorId`, `Attachments.UploadedBy`, `Payments.ActorId` | `Accounts.Id` | Writers attribute the authenticated account; system history may have null actor. No account FK; direct SQL can create dangling references. |
| `Outbox.RecipientId` | `Accounts.Id` | Selected by business recipient rules. Delivery creates `Notifications.UserAccountId`, which does have an FK. No outbox-recipient FK. |
| `Outbox.ResourceId`, `Notifications.ResourceId` | Resource selected by `Kind` | Polymorphic references resolve by event kind; no universal resource FK. Resource access must be checked again when opening a notification. |
| `Audit.ActorId`, `Audit.BuildingId`, `Audit.ResourceId` | Account, authorized building, and `EntityType`/action-specific entity or attempted operation | No FKs. Audit can retain deleted resources, system/anonymous actors, and failed attempts with no committed entity. Scope comes from the verified operation, not an untrusted request building ID. |
| `Meters.Utility`, `Tariffs.Utility` | `ConfigurationEntries(Kind=UtilityType, Name)` | Names are normalized/validated by the API when required; no FK or SQL enum constraint. Existing historical labels are not rewritten when a type is disabled. |
| `WorkOrders.Priority`, `Announcements.TargetRole` | Priority/SLA policy selection and eligible audience | SQL CHECKs enforce defined integer ordinals; policy selection and audience authorization remain application-owned, not relational FKs. |

Work-order/unit and meter/unit use composite `(UnitId, BuildingId)` FKs;
announcement/floor uses `(FloorId, BuildingId)`. These enforce ancestor equality
in SQL. Unit and floor alternate keys `(Id, BuildingId)` are their targets.
The nullable meter unit and announcement floor still permit building-wide rows;
their direct building FKs prevent dangling buildings when the child is null.
Household/member/lease scope and technician eligibility likewise require
backend rules beyond referential integrity. All configured FKs use restricted
deletion; none of these relationships implies cascade deletion.

## Normalization and deliberate exceptions

### 3NF baseline

Independent subjects have their own relations: person versus login account,
building/floor/unit, household versus dated membership, lease versus actual
occupancy, meter versus readings, run versus statement versus charge line, and
announcement versus recipient inbox state. Membership and ownership are dated
association relations, not comma-separated lists. Roles are individual grants,
not columns such as `IsManager1` or JSON resident lists.

Non-key facts generally depend on the relation's key, not another non-key
description. Names and addresses are not copied into leases or current account
rows. Candidate/unique keys express business identity separately from GUID PKs.
This is **3NF-oriented with the explicit exceptions below**, not an assertion
that every stored value is fully normalized. Not every multirow invariant can
be expressed by a key or CHECK.

### Normal-form review and functional dependencies

Here `A -> B` means that one value of A determines B under the stated business
rule. A surrogate ID alone does not remove a transitive dependency or make an
embedded aggregate relationally normalized.

| Review | Applied design / dependency | Anomaly avoided or explicit exception |
|---|---|---|
| 1NF: no repeating relational groups | Each role grant, household member, owner, meter reading, charge line and payment is a separate row. Scalar address/text values are treated as whole values by current queries. | No `Resident1/Resident2`, repeated payment columns or comma-separated member IDs. Dashboard and audit JSON are explicit aggregate exceptions, not hidden normalized child tables. |
| 2NF: non-key facts depend on the whole candidate key | `(BuildingId, Number)` identifies a floor/unit; `(MeterId, Date)` identifies an original reading and its value; `(BuildingId, Utility, EffectiveFrom)` identifies a tariff and its rate. Building names live in Buildings, meter serials in Meters, not in those dependent rows. | Changing a building name or meter serial does not require updating every floor or reading. `(BillingRunId, UnitId)` identifies an issued statement; billed household and total describe that issued fact. |
| 3NF: separate independent non-key facts | `Accounts.PersonId -> People.DisplayName`; a lease references its unit and household rather than storing their current labels. Membership and ownership hold dated relationships, not copies of a person's identity. SLA hours belong to the priority policy, not every order. | Person/profile or policy edits do not create inconsistent copies across current operational rows. Persisted order deadlines are intentional historical/workflow facts, not a second editable SLA policy. |
| Transitive ancestor dependency | `Units.FloorId -> Floors.BuildingId` and `WorkOrders.UnitId -> Units.BuildingId` while child rows also store BuildingId. | These are deliberate exceptions. Composite FKs enforce agreement for both. Neither exception is called strict 3NF. |
| Derived and historical facts | Statement total is the issued sum of lines; normalized username is derived from username; current order status is also represented in transition history. | These are deliberate duplication choices documented below, with the write boundary responsible for consistency. Current tariffs, membership or profile edits must not rewrite issued history. |
| Associative versus embedded state | Household membership and ownership are relational associations; dashboard layout and heterogeneous audit changes are stored JSON aggregates. | Relational joins and constraints remain available for associations. JSON accepts weaker SQL structure enforcement in exchange for atomic aggregate storage; API validation/redaction owns that boundary. |

Independent event facts such as a payment amount/time, publication time or
revocation time depend on that event's key. Foreign-key absence, application-only
checks and missing indexes are integrity/performance boundaries, not proof of
either normalization or denormalization. Consult the exception register for the
complete retained deviations; this documentation does not silently redesign or
migrate the working schema to claim an entirely strict-3NF database.

### Denormalization, snapshots, embedding, and trade-offs

| Decision / affected fields | Why retained | Consistency owner and trade-off |
|---|---|---|
| `Units.BuildingId` repeats the floor's building; `WorkOrders.BuildingId` repeats the unit's building | Fast building scope, indexes and authorization paths | Composite FKs enforce floor/unit and unit/work-order agreement. The API still derives scope from the authorized target. |
| `Meters.BuildingId` plus optional `UnitId`; announcement building plus optional floor | A shared meter or whole-building notice has independent building scope, while unit/floor targeting repeats an ancestor | Composite FKs enforce ancestor equality when a child is present. Direct building FKs retain valid scope when the optional target is null. |
| `People.BuildingId`, `Households.BuildingId` | Explicit management scope for records before a lease exists; legacy null scope remains supported | These are scope facts, not authoritative current residence. Current occupancy is derived from dated associations. Avoid trying to synchronize them to every move automatically. |
| `LocalCredentials.NormalizedUserName` | Derived uppercase lookup key with uniqueness while preserving entered username | Provisioning derives both atomically. No SQL computed-column expression; direct SQL could desynchronize them. Password hashes are credentials, never dictionary examples or audit payloads. |
| `WorkOrders.Status` alongside append-only `History.Status` | Efficient current queue plus historical transitions | Transition/job writers save current status, history, audit and notices transactionally. History has resulting status/time, not a complete old/new assignee or reason model. |
| `WorkOrders.DueAt`, `AutoCloseAt`, `SlaBreached`, `ResolvedAt` | Persist workflow deadlines, resolution time and whether a breach was processed; do not reinterpret an old deadline using today's SLA | Work-order rules/scheduler own updates and reprioritization. These flags/times are not a fresh calculation of every possible current SLA indicator. |
| `ReadingCorrections.PreviousValue` alongside corrected `Value` and ordered `Sequence` | Self-describing, append-only correction chain without rewriting the original reading | Building lock, expected sequence, monotonic checks and unique reading/sequence constrain writes. Previous-value continuity is an application invariant, not a SQL CHECK. |
| `Statements.HouseholdId`, `UnitId`, `Total`; `StatementLines.Description`, `Amount` | Snapshot billed ownership, rendered charges and rounded totals at issue time; never recompute issued history from today's leases/tariffs | One issuance transaction; EF guards and SQL triggers preserve content. No stored `LeaseId`, tariff/reading line FK, quantity or rate snapshot: line descriptions/amounts are not a full normalized calculation-provenance ledger. |
| `Statements.Overdue` | Scheduler marker used to avoid repeat overdue processing/notifications | Mutable exception to issued content. It is not a live unpaid-balance flag and is not reset when a payment arrives; balances are calculated from payments. |
| `Announcements.Published`, `Expired` with schedule timestamps | Track processed publication/expiry and withdrawal; prevent duplicate scheduled effects | API/worker own flags. `Expired=true` also represents withdrawal before natural expiry, so it cannot be derived from `ExpiresAt` alone. |
| Outbox plus Notifications (`Kind`, `ResourceId`, recipient/account) | Transactional event delivery and separate per-recipient read state | Worker writes notification using outbox ID and marks delivery within one transaction; unique outbox keys plus worker lock support retries. This copies delivery metadata, not message bodies or user directories. |
| `Audit.ChangesJson` and `EntityType`/`ResourceId`; repeated actor/building metadata | Heterogeneous immutable before/after change sets and failure context, independent of mutable/deleted domain rows | Allowlisted application serialization/redaction; no JSON-schema/`ISJSON` CHECK or resource/account/building FK. Audit is evidence, not the editable source of domain state. Legacy unknown fields stay Unknown. |
| `DashboardPreferences.LayoutJson` | One account-owned UI aggregate: ordered module IDs, size map and hidden-module list; changes are saved together | API validates names/sizes/limits and rowversion. SQL stores `nvarchar(max)` (EF max-length metadata 50,000), not child rows or JSON-enforced schema. Layout never grants resource access. |
| `Attachments.Content` as `varbinary(max)` with media metadata | Keep a bounded photo and its order record in the same SQL storage/backup boundary | SQL size check and API PNG/JPEG signature validation; more database/backup size than object storage. Not a base64/JSON document or external public URL. |
| `Readings.Photo` with nullable `PhotoContentType` | At most one immutable optional image belongs to one reading and commits with it; no child fanout or new relationship | Binary SQL storage follows the existing bounded attachment approach. Lists project media type only; a scoped endpoint downloads bytes. Higher SQL/backup volume is deliberate; historical nulls remain null. |
| Building `Address`, user text and statement line `Description` are scalar strings | Current reads display whole values; no address-component queries or structured line subtype is implemented | Do not pretend street/postcode, unit-of-measure or source-charge columns exist. Split them in a future model change if requirements need structured predicates. |
| Enum integers and utility/event kind strings instead of reference tables for every domain | Small code-owned domains and extensible event labels avoid artificial joins | Named SQL CHECKs enforce Role, WorkStatus, Priority, ConfigurationKind and AllocationMethod ordinals, including optional announcement roles. Changing or extending a domain requires a migration/compatibility plan. Utility and event strings remain application-owned. |

No persisted paid balance, occupied-map bit, repair-map marker, dashboard
financial summary, billing preview/fingerprint, or resident-name list is added.
Those are derived queries/projections; in-memory caches are not new tables.
See [ADR 005](../adr/005-local-read-cache.md) for existing bounded read caches.

### BE-C09 complementary trigger extension (2026-12-13)

The hybrid audit migration keeps all 33 tables, 223 columns, keys, indexes and
relationships unchanged; the ERDs above therefore do not gain any FK lines.
Roles, Leases, WorkOrders, History, Readings, ReadingCorrections, BillingRuns,
Statements, StatementLines, Payments and Announcements gain AFTER capture
triggers. These append row-level `database.*` records to the existing Audit
aggregate alongside semantic application events. This is deliberate duplicate
storage of evidence at two different levels, not a duplicated business event.

Audit remains a heterogeneous JSON snapshot with soft references. Database
triggers own row snapshot allowlists, redaction, persisted-ancestor visibility
and transactional persistence; application hooks retain semantic actions,
authentication/rejection outcomes and request/job attribution. A cross-building
update records global/admin-only scope. Unknown external writers are not
attributed to an invented application account. No credential/session tables or
audit-to-audit trigger is added, and immutable-history guards remain authoritative.
See the [capture architecture](audit-capture.md) for context cleanup, correlation
limits and the updated write/read access pattern.

### Transactions and immutable history

**SEC-10 (2026-12-18):** unannotated permission denials reuse Audit with
`access.denied`/`OperationAttempt`, null building scope and existing actor
soft references. The embedded failure context adds a developer-defined route
template, never raw request values. Existing semantic role/sign-in records
also supply safe operational logs; no second event store is introduced.
Tables, columns, ERDs, indexes, relationships, access patterns and deliberate
JSON embedding are unchanged. Failure rows remain administrator-only.

Use the [ADR 002 invariant table](../adr/002-database-engine-and-hosting.md#how-the-current-implementation-enforces-correctness)
and [audit architecture](audit-capture.md) with this model:

- Lease writers must hold an explicit transaction, lock the unit row even when
  no lease exists, and recheck availability before writing and committing.
  Lease and occupancy guards pin the same `PK_Units` index. The helper rejects
  transactionless use and unsafe dirty-read/snapshot isolation. A unique interval
  index alone cannot
  prevent overlaps; see the [controlled SQL race proof](data-integrity.md).
- Billing uses a building lock/serializable transaction; run, statements,
  lines, success audit and outbox commit together. Payments lock account and
  statement, validate remaining balance, and use actor/idempotency uniqueness.
- [ImmutableHistory](../../backend/Migrations/ImmutableHistory.cs) and the
  [correction migration](../../backend/Migrations/20261208174303_StructuredAuditRecords.cs)
  block SQL UPDATE/DELETE on Audit, History, Readings, ReadingCorrections,
  Tariffs, StatementLines, Payments and BillingRuns. Statement trigger protects
  identity, run/unit/household and total while allowing the overdue marker.
  Inserts still require application validation; SQL owners can bypass controls.
- Failure audit uses an independent scope after a rejected/rolled-back
  operation; do not claim a success row survived rollback. Outbox delivery
  shares the worker transaction with the recipient notification.

## Keeping the evidence current

For **every design or architecture change**, review this model and dictionary
in the same change. Update affected diagrams, fields/types/nullability,
keys/indexes/checks, access patterns, normalization decisions and enforcement
boundaries alongside entities, mappings, migrations and feature specs. If the
model is unchanged, explicitly explain why in the PR architecture section.
Do not silently treat this revision-pinned inventory as current after a schema
change. [AGENTS.md](../../AGENTS.md#specs-and-architecture) and the
[PR template](../../.github/pull_request_template.md) require that review.

For a model change, compare the EF snapshot/context and migration SQL (including
custom triggers), inspect every affected query/writer and run focused SQL
regressions. A diagram does not substitute for database tests. For documentation
changes, compare all 33 tables/columns/FKs and keys against source, check local
links and render the Mermaid blocks; do not run deployment/bootstrap just to
publish a diagram.

## DB-C02 acceptance evidence

### Initial DB-C02 verification performed (2026-12-09)

- Compared the dictionary with the revision-pinned EF snapshot: **33 tables,
  223 columns**, including exact SQL types and nullability. Common Id/Version
  columns count once per physical table, not just once in the shared definition.
- Compared diagram edges with every snapshot relationship: **39 physical
  foreign keys**, including the composite unit/floor key and unique/nullable
  relationship cardinalities. Soft references are not counted as foreign keys.
- Compared the dictionary with all **49 secondary index definitions** and
  **14 named CHECK expressions** in the snapshot; separately reviewed alternate
  keys, application rules, and the custom immutability migrations.
- Rendered **all three Mermaid ERDs successfully** with Mermaid CLI 11.12.0
  in headless Microsoft Edge. Rendering tools and generated verification
  artifacts stayed outside the repository; no application dependency changed.
- Checked **80 relative documentation links/anchors**, including every changed
  AI instruction/prompt entry point, and `git diff --check`. All six AI entry
  points (root/frontend instructions, Copilot instructions, and three reusable
  prompts) now require architecture review and same-change documentation updates.
- Retrieved the complete project board and verified DB-C02's acceptance text
  against the issue; re-fetched both target branches and confirmed the reviewed
  revisions above were unchanged. No issue was closed or board status changed.
  This is source/documentation validation, not a live database inspection.
  Runtime tests and redeployment are not needed for this documentation-only
  change; no new runtime-test or deployed-schema result is claimed.

| Acceptance point | Evidence |
|---|---|
| SQL ERD covering M1-M7 | Three ERDs above, all 34 application tables, plus module/access matrix and explicit application-only references. |
| Data dictionary | [Dictionary](data-dictionary.md): every persisted column, SQL type/nullability, keys, relationships, checks, enum values, concurrency and history rules. |
| Normalize to 3NF where appropriate | 3NF baseline and association/entity boundaries above. |
| Explain deliberate denormalization/embedding | Decision-by-decision table above, including current limitations and consistency owners. |
| Diagrams/dictionary in architecture docs | Both files live in `docs/architecture`; linked from root README. |
| Maintain with design changes | Explicit same-change update rule in contributor instructions and PR checklist. |

This records schema coverage, not implementation of missing optional features.
For example, there are no persisted labor/parts, repair ratings, signed lease
documents, notification category preferences, external payment transactions,
or a separate approval-state model. The M1-M7 specs retain feature-level gaps;
adding these features must extend this evidence rather than invent tables in
the diagram ahead of an approved design.
