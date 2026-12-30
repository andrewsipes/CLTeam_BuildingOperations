# M1-M7 SQL data dictionary

## PX-01 query-access amendment (2026-12-29)

The [server-list contract](../specs/px-01-server-list-queries.md) adds optional
predicates and ordering over existing columns only. Units use BuildingId,
DeletedAt, FloorId, IsCommonSpace, Number, Type and Area; People retain active/
group/contact predicates and order by DisplayName/Email. Meters use the existing
building/resident-unit scope, SerialNumber/Utility/UnitOfMeasure/unit-number
search and nullable installation/retirement dates. Tariffs use building/utility,
EffectiveFrom and Rate. Runs use building/allocation, issuance, period/due dates
and SharedCost. Statements use the existing historic household scope, run
building/issuance, UnitId/Overdue and independently derived adjustment/balance
values. All lists retain filtered totals and ID tie-breakers.

Metadata returns distinct scoped unit IDs/numbers and utility names through
these same read paths. No physical definition, type/nullability, key,
relationship, CHECK, index key order/direction/uniqueness/INCLUDE/filter,
normalization or embedded storage changes. Substring/aggregate/alternate sorts
are not universally covered by existing indexes; see the
[index rationale](index-tuning.md#px-01-read-path-amendment-2026-12-29).

## DB-C06 nonmaterialized reporting objects (2026-12-22)

No table columns, keys, indexes or EF snapshot change.
[Definitions, deployment and automated evidence](programmable-data-objects.md)
cover the new view and two inline table-valued functions.

| Object / field | SQL type / semantics |
|---|---|
| `dbo.StatementBalances` | One row per issued statement; no independent storage, PK or rowversion. |
| StatementId, BillingRunId, BuildingId, UnitId, HouseholdId | Existing `uniqueidentifier` source identities; building derives from the billing run, household/unit from the issued statement. |
| From, Until, DueDate | Existing billing-run `date` values; no new temporal rule. |
| Total | Existing statement `decimal(18,4)`. |
| Paid | Current payment sum `decimal(28,4)`; zero when no payments. Positive two-place payment CHECK remains unchanged. |
| Balance | `decimal(29,4)` Total minus Paid, preserving four-place precision; negative credits remain visible. |
| `dbo.StatementBalancesForBuilding(@BuildingId uniqueidentifier)` | Same columns, explicit equality filter; null/unknown scope returns no rows. Empty GUID is never a global-scope wildcard. Not authorization. |
| `dbo.OutstandingStatementsForBuilding(@BuildingId uniqueidentifier, @AsOf date)` | Same columns plus `DaysPastDue int`; Balance > 0 and DueDate < @AsOf. Null date returns no rows. Uses current payment totals, not historical payment reconstruction. |

Neither function adds ordering, pagination, a clock/default date, or an active
unit/current-lease filter. Existing `TR_Payments_AuditCapture` is reused unchanged;
its metadata/transaction semantics below still apply. New SQL objects expose
no person-contact values and introduce no runtime privilege changes.

## M2-04 archive/restore amendment (2026-12-21)

`Units.DeletedAt` is nullable SQL `datetimeoffset`: null means active,
otherwise the UTC removal timestamp. The original primary key, floor/building
FKs, rowversion and all historical relationships remain. There is deliberately
no global EF filter: active views filter explicitly; authorized history can
still join removed units. No new table, relationship or index is introduced.
The model adds one column. Restore clears this marker under the existing
building/unit locks with an explicit rowversion; it does not recreate children.

`CK_LayoutFeature_FixedSize` enforces Width=90 and Height=80 for Kind 0/1
in SQL. Recognized legacy common-area unit labels use the equivalent
application rule, not a new SQL label-based constraint. The forward migration
preflights final geometry and aborts on expansion overlap; generic Stairwell
labels become Stairs. Positions, custom structural labels and histories remain.
Active relationship and unissued-billing guards are transactional application
rules, not cascading deletes or database-wide soft-delete filters.

Part of [DB-C02 (#109)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/109).
Read with the [ERDs, access patterns and normalization decisions](data-model.md).
Reviewed 2026-12-09 at preview `1ad9bb440b74dcd7bd2741458db3f35855b49a1f`.
Constraint definitions below include the subsequent
[DB-C03 migration and integrity evidence](data-integrity.md).

**M2-01 update (2026-12-13):** the `PropertyInventory` migration extends the
same 33 tables from 223 to 227 columns. Added fields, checks and legacy-null
semantics are recorded in the M2 section below; relationships/indexes remain
unchanged.

**M1-03 update (2026-12-14):** `PersonContacts` extends the same 33 tables
to 229 columns. The two required person-contact columns below do not change
account cardinality or role scope.

**M1-03 deletion follow-up (2026-12-15):** `PersonDeletion` adds nullable
`People.DeletedAt`: 33 tables, 230 columns. Existing rows remain active (null).

## Reading the dictionary

**M2-04 whole-floor transaction (2026-12-21):** no dictionary/schema change.
The additional `removedUnits` transport collection carries existing Unit Id
and Version values, not a new column. Draft-only removal lists are client memory.
Deletion checks existing lease/draft/ownership/meter/repair/statement references;
restrictive SQL foreign keys remain unchanged.
The floor batch API reuses existing Unit/LayoutFeature Id, Version, floor and
building keys and decimal geometry columns. Client-generated IDs apply only
to new rows; existing versioned rows cannot be overwritten by creation.
Final-arrangement overlap checks run under the existing building update lock,
with audited all-or-nothing commit. Draft collections exist only in the API
request/client memory, not in SQL or browser storage.

**M2-02 update (2026-12-15):** after the M3 draft table, `UnitAvailability`
adds one nullable column: **34 application tables, 238 columns**.

The 36 table headings below use physical table names, with the C# entity in parentheses.
SQL types/nullability come from the
[EF snapshot](../../backend/Migrations/OperationsDbContextModelSnapshot.cs);
business meanings come from [entities](../../backend/Shared/Entities.cs) and
their writers. Relationships, checks and indexes also use
[OperationsDbContext](../../backend/Shared/OperationsDbContext.cs).
No sample customer values, credentials or runtime data are included.

Every table **except DashboardPreferences** includes both common columns below.
They are defined once rather than omitted implicitly from the inventory.
DashboardPreferences has its own PK and explicitly repeats Version.

### LayoutFeatures (LayoutFeature; M2-04, 2026-12-20)

Includes the common Id/Version columns defined below.

| Column | SQL type | Null | Meaning |
|---|---|---|---|
| BuildingId | uniqueidentifier | No | Scope repeated in the composite floor FK; not independent authorization. |
| FloorId | uniqueidentifier | No | `(FloorId, BuildingId)` references Floors `(Id, BuildingId)`; restricted deletion. |
| Kind | int | No | CHECK 0 Stairwell, 1 Elevator, 3 Corridor, 4 Wall; JSON uses names. Removed value 2 is not reused. |
| Label | nvarchar(100) | No | Required trimmed display label; nonblank SQL CHECK; audit-redacted text. |
| X, Y | decimal(18,4) | No | Nonnegative top-left SVG coordinates, each at most 1,000,000. |
| Width, Height | decimal(18,4) | No | Positive bounds, each at most 1,000,000. |
| QuarterTurns | int | No | CHECK 0-3; rotates the feature symbol within its saved bounds. |

Nonunique index `(FloorId, BuildingId)` supports the FK. Features are shared
building geometry, not account preferences or inventory Units. No status,
occupancy or financial state is copied here. Feature writes use application
audit capture; this migration does not add database audit triggers.

| Common column | SQL type | Null | Meaning / generation |
|---|---|---|---|
| `Id` | `uniqueidentifier` | No | PK. Application normally creates a GUID (`Entity.Id`); not a SQL identity counter or a universal database GUID default. Notification delivery deliberately reuses the outbox GUID. |
| `Version` | `rowversion` | No | SQL-generated 8-byte optimistic concurrency token on insert/update. Not a date/time; API serializes bytes as base64. Does not itself make records immutable. |

`FK -> Table.Column` means a real restricted-delete SQL FK. **Soft reference**
means application attribution/resolution, not a SQL constraint. A nullable FK
permits no parent; required FKs require one parent. Unique FK/PK relationships
are one-to-zero-or-one from the parent; others are one-to-zero-or-many.
All declared FKs restrict deletion. Index tuples preserve column order;
PKs and explicitly listed alternate keys are unique too.

`date` is a calendar date, not a timestamp. Dated intervals use exclusive
`Until` and include `From`; nullable Until means open-ended where supported.
Event times use `datetimeoffset` and application UTC time. SQL does not force
zero offsets or enforce all temporal ordering rules. Decimal fields are
`decimal(18,4)`; financial output is rounded by billing rules to two places,
not a blanket SQL scale-2 constraint. Quantities/areas have no stored unit-of-
measure column; do not infer a configurable measurement system.

C# initializers (for example Enabled=true, Width=1 or Status=Submitted) are
application defaults, not guaranteed SQL DEFAULT constraints. Migration
backfill defaults are not newly proven business history. Non-null strings
may still be blank unless API validation or a specific CHECK rejects them.
No column is a computed column in this model.

## Enumerations and structured values

| Domain | Persisted values / interpretation |
|---|---|
| `Role` | int: 0 Administrator, 1 BuildingManager, 2 Resident, 3 Technician. Nullable announcement target means all eligible roles, not public access. |
| `WorkStatus` | int: 0 Submitted, 1 Triaged, 2 Assigned, 3 InProgress, 4 Resolved, 5 Closed, 6 Cancelled, 7 OnHold. Rejection uses Cancelled; reopen uses InProgress, not extra stored values. |
| `Priority` | int: 0 Low, 1 Normal, 2 High, 3 Urgent. |
| `AllocationMethod` | int: 0 Equal, 1 FloorArea. |
| `UnitType` | nullable int: 0 Apartment, 1 Commercial, 2 Storage, 3 Parking. Null denotes a common area or an unrecorded legacy type. JSON uses enum names, not ordinals. |
| `ConfigurationKind` | int: 0 Category, 1 UtilityType. |
| Audit classification | Strings: actor kind Account/System/Anonymous/Unknown and outcome Success/Failure/Unknown. EntityType uses application entity names or explicit operation-attempt context. These are not SQL enums/CHECK lists. |
| `Audit.ChangesJson` | JSON object. Successful entity changes normally have `changes[]` with `entityType`, `entityId`, `operation`, `before`, `after`; operation/failure records use explicit structured context instead. Fields are allowlisted; free text is redacted. Legacy rows may contain `{}`. No SQL JSON validity CHECK. |
| `DashboardPreferences.LayoutJson` | JSON aggregate with `order` (module ID array), `sizes` (module ID -> width/height object), `hidden` (module ID array). API validates uniqueness/length/count and size domains; no SQL JSON validity CHECK. |
| Utility and event labels | Utility names are normalized strings checked against enabled UtilityType configuration at relevant writes. Notification/outbox Kind and audit Action are semantic labels, not a closed schema enum. |

Named SQL CHECKs constrain every persisted integer enum to these values.
Role assignments additionally enforce global-versus-building scope. Checks do
not validate permitted status transitions, role eligibility or SLA selection.

### BE-C09 hybrid evidence metadata (2026-12-13)

The trigger migration adds no columns, types, nullability changes, keys, indexes
or relationships. Existing Audit fields also carry complementary database
records. `Action` uses `database.<EntityType>.inserted`, `.updated` or `.deleted`;
`ChangesJson.source` is `DatabaseTrigger`, with the existing `changes[]` shape.
Database before/after enum values are persisted integer ordinals, not application
enum-name strings. Text is redacted using a frozen migration allowlist.

`ActorId`/`ActorType` and `CorrelationId` come from unambiguous application save
metadata or explicit SQL writer context, not a new FK/authentication guarantee.
Without context, actor is Unknown/null and correlation is a generated `sql:`
statement identifier. `At` is UTC database capture time and `Outcome` is Success
only for committed writes. Rolled-back rows disappear with their transaction;
rejected application operations still use independent application failure records.
Building scope is derived from persisted ancestry; cross-building updates are
global/admin-only. The [capture architecture](audit-capture.md) lists the covered
tables and context isolation/failed-external-write boundaries.

## M1: identity and personal settings

### People (Person)

Shared with M3. One person can have no account or one account.

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `BuildingId` | `uniqueidentifier` | Yes | FK -> Buildings.Id; management scope, not necessarily current residence. Null supports global/legacy people. |
| `DisplayName` | `nvarchar(120)` | No | Current person's display name; not a historical snapshot in audit views. |
| `Email` | `nvarchar(254)` | No | Required contact address; MVC EmailAddress validation; not a login key and not unique. |
| `Phone` | `nvarchar(50)` | No | Required contact number; MVC Phone validation; not unique. |
| `DeletedAt` | `datetimeoffset` | Yes | UTC logical-deletion time; null means active. Application hides deleted contacts from active selectors and blocks authorization/provisioning. Historical joins retain the row. |

Indexes: nonunique `(BuildingId)`. No unique-name or unique-contact constraint.
`CK_Person_Contact` rejects SQL null/space-only contacts (nulls also fail NOT NULL).
Email/phone syntax is application validation, not a SQL-format guarantee.
Person updates require the common 8-byte rowversion even for unchanged values;
account/role versions are independent. Audit changes redact DisplayName,
Email and Phone. Authorized global administrators read/edit global people;
building managers read/edit scoped people, and residents read only their own
person row through the existing building authorization projection.
Administrator deletion uses the common person rowversion and blocks self-deletion.
It sets DeletedAt, disables the optional account and revokes sessions atomically;
no relationship rows or credentials are erased. Account versions are advanced
even if already disabled, so stale re-enable attempts fail. This cross-table
policy is application-only, not a SQL CHECK, trigger, global query filter or
changed FK. Audit retains DeletedAt while continuing to redact contact values.
SEC-13 adds a read-only projection of `DisplayName`, `Email`, and `Phone`
for the signed-in person's own account. No column, constraint, index, or
relationship changes. See [field purposes and retention](../operations/privacy-and-retention.md).

### Accounts (UserAccount)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `ObjectId` | `uniqueidentifier` | No | Unique identity object mapping; Entra object ID for linked sign-in, generated synthetic ID for local-only provisioning. Not an access token or tenant ID. |
| `PersonId` | `uniqueidentifier` | No | FK -> People.Id; unique, at most one account per person. |
| `Enabled` | `bit` | No | Account access switch. Disable also revokes sessions through application logic. |

Unique indexes: `(ObjectId)`, `(PersonId)`.

### LocalCredentials (LocalCredential)

Development/local-auth storage; not a public registration system.

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `UserAccountId` | `uniqueidentifier` | No | FK -> Accounts.Id; unique, at most one local credential per account. |
| `UserName` | `nvarchar(64)` | No | Display/input username retained after trimming. |
| `NormalizedUserName` | `nvarchar(64)` | No | Uppercase-invariant username lookup/uniqueness key, derived by provisioning. |
| `PasswordHash` | `nvarchar(512)` | No | Sensitive salted password-hash representation; never return, log or audit. No plaintext password column. |
| `FailedAttempts` | `int` | No | Failed-password count for lockout processing. |
| `LockedUntil` | `datetimeoffset` | Yes | Lockout deadline; null when not set. |

Unique indexes: `(NormalizedUserName)`, `(UserAccountId)`. Lockout thresholds
and password rules are application configuration/validation, not SQL CHECKs.

### Sessions (UserSession)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `UserAccountId` | `uniqueidentifier` | No | FK -> Accounts.Id; owner of a revocable application session. |
| `CreatedAt` | `datetimeoffset` | No | Creation time used for absolute lifetime. |
| `LastSeenAt` | `datetimeoffset` | No | Last accepted activity for idle expiry. |
| `ExpiresAt` | `datetimeoffset` | No | Persisted maximum session expiry deadline. |
| `RevokedAt` | `datetimeoffset` | Yes | Revocation time; null means not explicitly revoked, not necessarily unexpired. |

Nonunique index: `(UserAccountId, RevokedAt)`; PK supports ticket/session lookup.
No stored provider token/cookie/password. Session validity also checks enabled
account and idle/absolute timeout rules.

### Roles (RoleAssignment)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `UserAccountId` | `uniqueidentifier` | No | FK -> Accounts.Id. Multiple additive grants per account. |
| `Role` | `int` | No | Role ordinal defined above. |
| `BuildingId` | `uniqueidentifier` | Yes | FK -> Buildings.Id; null only for Administrator under CK_Role_Scope. |

Unique index `(UserAccountId, Role, BuildingId)` is **unfiltered**, including
null scope; nonunique `(BuildingId)`.
`CK_Role_Scope`: `(Role=0 AND BuildingId IS NULL) OR
(Role BETWEEN 1 AND 3 AND BuildingId IS NOT NULL)`.

### DashboardPreferences (DashboardPreference)

M1 account ownership / M7 dashboard presentation. **No common Id column.**

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `UserAccountId` | `uniqueidentifier` | No | PK and FK -> Accounts.Id; optional one saved layout per account across buildings. |
| `LayoutJson` | `nvarchar(max)` | No | Account-owned module layout aggregate; EF MaxLength metadata is 50,000, not a bounded SQL nvarchar(50000) type or SQL length CHECK. |
| `Version` | `rowversion` | No | SQL-generated concurrency token; stale saves conflict. |

No additional indexes. API only accepts the current account; module names
never authorize access to underlying data.

## M2: properties and floor maps

### Buildings (Building)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `Name` | `nvarchar(120)` | No | Display label. |
| `Address` | `nvarchar(300)` | No | Whole display address; no structured postcode/street columns. |
| `Contact` | `nvarchar(200)` | No | Management contact text; legacy backfill empty means not recorded. UI requires a contact; API permits empty for compatibility. Redacted in audit snapshots. |
| `Status` | `nvarchar(40)` | No | `BuildingStatus` enum converted to exact Active/Inactive strings, not unit occupancy/repair state. New-row application/SQL default Active. Redacted in audit snapshots. |
| `PaymentDueDays` | `int` | No | Default 30 days after UTC issuance; manager-controlled using building rowversion. SQL CHECK >= 0; application also bounds calendar arithmetic. |

No secondary indexes or unique-name constraint. `CK_Building_Status` uses binary
comparison and exact byte lengths to permit only Active/Inactive, including for
direct SQL writes. API enum validation rejects unknown statuses; an omitted API
update preserves contact/status. The additive `BuildingStatusOptions` migration
requires explicit classification of unrecognized historical values, including
the earlier `Not recorded` backfill, rather than inventing their business state.
Only the reserved Cedar fixture with a matching v2 seed marker is changed from
its original synthetic value to Inactive.

### Floors (Floor)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `BuildingId` | `uniqueidentifier` | No | FK -> Buildings.Id. |
| `Number` | `int` | No | Floor level, unique within a building; negative basement levels are permitted. |
| `Name` | `nvarchar(100)` | No | Human-readable floor label. |

Unique index `(BuildingId, Number)`; alternate key `(Id, BuildingId)` is the
principal key for Units' composite FK.

### Units (Unit)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `BuildingId` | `uniqueidentifier` | No | Part of composite FK -> Floors(Id, BuildingId); repeated building scope, not an independent Buildings FK. |
| `FloorId` | `uniqueidentifier` | No | With BuildingId, FK -> Floors(Id, BuildingId). |
| `Number` | `nvarchar(30)` | No | Unit/common-space label, unique within building. |
| `Area` | `decimal(18,4)` | No | Positive floor area in square metres, used for weighted allocation. |
| `Type` | `int` | Yes | UnitType ordinal above; null for common areas or unknown legacy inventory. |
| `Rooms` | `int` | Yes | Recorded room count, integer 0-1000; zero valid for parking/storage. Null for common areas or unknown legacy inventory. |
| `X` | `decimal(18,4)` | No | Floor-map rectangle origin x. |
| `Y` | `decimal(18,4)` | No | Floor-map rectangle origin y. |
| `Width` | `decimal(18,4)` | No | Positive rectangle width; application initializer 1. |
| `Height` | `decimal(18,4)` | No | Positive rectangle height; application initializer 1. |
| `IsCommonSpace` | `bit` | No | Common area versus individually managed unit of any UnitType. Common-area labels include stairwell, basement, elevator and roof; no closed label enum. |
| `UnavailableReason` | `nvarchar(500)` | Yes | Private manual availability marker: null means available; a reason means Unavailable. Scoped manager writes only, with the unit rowversion. Not serialized through ordinary Unit/map responses. |

Unique index `(BuildingId, Number)`; nonunique `(FloorId, BuildingId)`.
Alternate key `(Id, BuildingId)` targets the composite work-order and meter FKs.
`CK_Unit_Area`: `Area > 0 AND Width > 0 AND Height > 0`.
No SQL bound on X/Y or map overlap. Occupied/open-repair indicators are derived.
The M2-04 overlap clarification (2026-12-20) adds an application check against
both Units/common areas and LayoutFeatures on the same floor, protected by
the existing building SQL update lock through commit. Geometry is rounded
to the existing four-decimal scale; touching edges/corners are permitted.
Creates and changed geometry/floor cannot introduce overlap. Retained data
is not repaired automatically; metadata-only legacy edits remain possible.
Privileged direct SQL writes are not covered by this application check.
`CK_Unit_UnavailableReason` permits null or a value with non-space content
under SQL LTRIM/RTRIM/LEN semantics. MVC/domain validation additionally rejects
all-whitespace reasons, trims accepted input and requires the marker/reason
combination. Clearing writes null. No SQL CHECK infers physical occupancy,
authorizes a manager or blocks leases/work while unavailable.
`CK_Unit_Type`: Type is null or between 0 and 3. `CK_Unit_Rooms`: Rooms
is null or between 0 and 1000. API writes clear Type/Rooms for common areas;
that cross-field rule is application-only, not a SQL CHECK. Older non-common
create requests default to Apartment/0; omitted update fields preserve recorded
values. Common areas are excluded from billing by their flag, not by nullability.
The application blocks changing common-area classification after draft, ownership,
lease, meter, work-order or statement references exist. Draft creation, lease
writes and unit classification use the same unit-row lock.

## M3: households, ownership, leases and occupancy

M3-05 projects a staff-only date lookup from `Leases`, `Occupancies`, `Members`,
`Ownerships`, and `People`. `IsOccupant` requires a non-cancelled effective lease
and both recorded occupancy and membership on the requested date. `IsOwner`
checks a separate ownership interval, including for common areas. These are
query results, not stored flags. The lookup redacts logically deleted contacts'
display names without altering their stored records, IDs, or relationships.

M2-07 read-projection note (2026-12-21): unit-detail occupancy, section permissions,
current lease, effective reading values, payment totals and dated history are
computed API fields, not database columns. History uses existing From/Until
periods, including exclusive ends; it does not invent an event timestamp for
cancellation or ownership changes. No stored type/nullability, key, index,
denormalization, retention rule or constraint changes.

### Households (Household)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `BuildingId` | `uniqueidentifier` | Yes | FK -> Buildings.Id; management scope supports a household before its first lease; null supports legacy rows. |
| `Name` | `nvarchar(120)` | No | Household label, not a copied member list. |

Nonunique index `(BuildingId)`. Current APIs require a building when creating;
nullable storage does not make all households globally visible.

### Members (HouseholdMember)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `HouseholdId` | `uniqueidentifier` | No | FK -> Households.Id. |
| `PersonId` | `uniqueidentifier` | No | FK -> People.Id. |
| `From` | `date` | No | Inclusive membership start. |
| `Until` | `date` | Yes | Exclusive membership end, null for open-ended. |

Nonunique indexes `(HouseholdId)`, `(PersonId)`.
`CK_Member_Dates`: `Until IS NULL OR Until > From`.
No unique person/household/date or SQL overlap exclusion is declared.

### Ownerships (UnitOwnership)

M3-02 (2026-12-14): one row per dated unit/person relationship; multiple
co-owners are supported, and ownership shares are not modeled. Required JSON
owner/start fields and rejection of the default start date are API rules, not
new SQL checks. `CK_Owner_Dates` enforces a null end or an end after the start.
Current resident-unit access uses `From <= today` and `Until > today` (or null),
alongside the building-scoped Resident role. The existing rowversion protects
date amendments; ownership records are retained rather than hard-deleted.

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `UnitId` | `uniqueidentifier` | No | FK -> Units.Id. |
| `PersonId` | `uniqueidentifier` | No | FK -> People.Id. |
| `From` | `date` | No | Inclusive ownership start. |
| `Until` | `date` | Yes | Exclusive ownership end. |

Nonunique indexes `(UnitId)`, `(PersonId)`.
`CK_Owner_Dates`: `Until IS NULL OR Until > From`.
No ownership-share percentage or unique-owner rule exists.

### LeaseDrafts (LeaseDraft)

| Column | SQL type | Null | Meaning |
|---|---|---|---|
| `UnitId` | `uniqueidentifier` | No | FK -> Units.Id; the unit determines manager scope. |
| `HouseholdId` | `uniqueidentifier` | No | FK -> Households.Id; same-building scope is checked by the API. |
| `From` | `date` | No | Inclusive proposed start. |
| `Until` | `date` | No | Exclusive proposed end. |
| `MonthlyRent` | `decimal(18,4)` | No | Proposed monthly rent. |
| `Currency` | `nvarchar(3)` | Yes | Uppercase, three-letter rent and deposit label; null when not recorded. |
| `Deposit` | `decimal(18,4)` | Yes | Agreed amount, 0 to 100,000,000; null when not recorded. Not a charge or payment. |
| `Notes` | `nvarchar(1000)` | Yes | Optional plain-text lease notes visible only to scoped managers; not copied verbatim into audit. |
| `PreviousLeaseId` | `uniqueidentifier` | Yes | Restrictive FK to `Leases.Id`; null for independent drafts. |
| `CancelledAt` | `datetimeoffset` | Yes | UTC cancellation time. Cancelled drafts remain in manager history and cannot activate. |
| `ContinueMemberships` | `bit` | No | Renewal-only manager opt-in to add new periods on activation; existing drafts default to false. |

Separate indexes support `UnitId`, `HouseholdId`, and `PreviousLeaseId`. `CK_LeaseDraft_Dates`
requires `Until > From AND MonthlyRent >= 0`. Drafts may overlap and do not
participate in effective-lease queries. Activation moves the terms and ID to
`Leases` in one transaction under the unit lock. The migration does not backfill
drafts; rolling it back drops unactivated drafts. A unit referenced by a draft
cannot be deleted or converted to common space while that draft exists.

### Leases (Lease)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `UnitId` | `uniqueidentifier` | No | FK -> Units.Id; API rejects common-space leases. |
| `HouseholdId` | `uniqueidentifier` | No | FK -> Households.Id; scope also validated by API. |
| `From` | `date` | No | Inclusive lease start. |
| `Until` | `date` | No | Exclusive lease end. |
| `MonthlyRent` | `decimal(18,4)` | No | Nonnegative agreed monthly rent. |
| `Cancelled` | `bit` | No | Cancellation flag; no separate Draft/Active/Ended state column. |
| `Currency` | `nvarchar(3)` | Yes | Same lease terms as above, copied on draft activation. |
| `Deposit` | `decimal(18,4)` | Yes | Same lease terms as above, copied on draft activation. |
| `Notes` | `nvarchar(1000)` | Yes | Same manager-only terms as above, copied on draft activation. |
| `PreviousLeaseId` | `uniqueidentifier` | Yes | Indexed restrictive self-FK; carried from a linked renewal draft. |
| `OriginalUntil` | `date` | Yes | Original exclusive end before termination. The effective end is still `Until`. |
| `TerminationReason` | `nvarchar(400)` | Yes | Scoped-manager termination reason, redacted in audit. |
| `EndedAt` | `datetimeoffset` | Yes | UTC timestamp of the natural Ended transition, written by the worker. |

Nonunique indexes `(UnitId, From, Until)`, `(HouseholdId)`.
`CK_Lease_Dates`: `Until > From AND MonthlyRent >= 0`.
`CK_Lease_Terms` and `CK_LeaseDraft_Terms` enforce uppercase currency format
and bound deposits to records with a currency. No historical values are inferred.
`CK_Lease_Termination` requires a paired original end and reason on a
non-cancelled lease, with the original end later than `Until`.
`CK_Lease_Ended` ensures Ended is exclusive of cancellation and early
termination and is recorded at or after `Until` in UTC. The filtered
`(Until, Id)` index supports bounded scans of unprocessed leases.
Rolling back scheduled ending drops the marker, not contractual dates.
Rollback removes the new metadata but does not undo shortened dates or
preserve cancellation protection for drafts under old code. Back up or
review the data before any rollback.
Non-overlap uses the shared unit-row transactional lock/rule; no SQL exclusion
constraint. The helper requires an explicit transaction held through the write
and commit, rejects dirty-read/snapshot isolation, and pins `PK_Units` for lease
and occupancy guards. Direct SQL must
use that protocol too; see [integrity evidence](data-integrity.md).
Writers also protect already-issued billing history.

### LeaseDocuments (LeaseDocument)

Columns in addition to `Id` (GUID PK) and `Version` (`rowversion`):

| Column | SQL type | Nullable | Purpose / constraints |
| --- | --- | --- | --- |
| `LeaseId` | `uniqueidentifier` | No | Restricted FK to `Leases.Id`; unique `IX_LeaseDocuments_LeaseId` |
| `UploadedBy` | `uniqueidentifier` | No | Restricted FK to `Accounts.Id`; nonunique `IX_LeaseDocuments_UploadedBy` |
| `UploadedAt` | `datetimeoffset` | No | UTC upload timestamp |
| `Content` | `varbinary(max)` | No | Original PDF bytes; `CK_LeaseDocument_Size` requires 1–2,097,152 bytes |

SQL rejects updates and deletes with `TR_LeaseDocuments_Immutable`. PDF shape,
lease status and permission checks are application rules. There is no stored
client filename or client MIME; list and metadata projections do not load bytes.

### Occupancies (Occupancy)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `LeaseId` | `uniqueidentifier` | No | FK -> Leases.Id; unique, at most one occupancy record per lease. |
| `From` | `date` | No | Actual occupancy start, separate from contractual dates. |
| `Until` | `date` | Yes | Actual exclusive occupancy end. |

Unique index `(LeaseId)`.
`CK_Occupancy_Dates`: `Until IS NULL OR Until > From`.
No SQL CHECK joins dates to the lease interval.

## M4: maintenance

### ConfigurationEntries (ConfigurationEntry)

Also supplies M5 utility-name configuration.

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `Kind` | `int` | No | Category or UtilityType discriminator. |
| `Name` | `nvarchar(30)` | No | Label/key within kind. Utility consumers store the normalized name, not this GUID. |
| `Enabled` | `bit` | No | Availability for eligible new writes; not permission to erase history. |

Unique index `(Kind, Name)`. Seed kinds include general category and
water/electricity/gas utility types. `CK_Configuration_Kind`: `Kind BETWEEN 0 AND 1`.
No FK from utility strings.

### SlaPolicies (SlaPolicy)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `Priority` | `int` | No | Unique priority ordinal; logical lookup from work order, not an FK target there. |
| `Hours` | `int` | No | Positive response/resolution deadline interval used by work-order rules. |
| `AutoCloseHours` | `int` | No | Positive configured auto-close interval; application also enforces the reopen-window minimum. |

Unique index `(Priority)`.
`CK_Sla_Hours`: `Hours > 0 AND AutoCloseHours > 0`.
`CK_Sla_Priority`: `Priority BETWEEN 0 AND 3`.
Seed Hours by priority: Low 168, Normal 72, High 24, Urgent 4;
AutoCloseHours initializer is 72, not proof of effective seven-day behavior.

### WorkOrders (WorkOrder)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `BuildingId` | `uniqueidentifier` | No | With UnitId, composite FK -> Units(Id, BuildingId); no separate Buildings FK. |
| `UnitId` | `uniqueidentifier` | No | With BuildingId, composite FK -> Units(Id, BuildingId); residential unit or common space. |
| `ReportedBy` | `uniqueidentifier` | No | FK -> Accounts.Id; eligible reporter, possibly selected by staff. |
| `TechnicianId` | `uniqueidentifier` | Yes | FK -> Accounts.Id; assigned technician, eligibility checked by API. |
| `CategoryId` | `uniqueidentifier` | Yes | FK -> ConfigurationEntries.Id; API requires enabled Category kind. |
| `Title` | `nvarchar(160)` | No | Public-facing work-order subject. |
| `Description` | `nvarchar(4000)` | No | Repair description; not automatically copied into audit. |
| `Status` | `int` | No | Current WorkStatus. |
| `Priority` | `int` | No | Current Priority; policy lookup is application-owned. |
| `CreatedAt` | `datetimeoffset` | No | Submission instant. |
| `DueAt` | `datetimeoffset` | No | Persisted SLA deadline. |
| `ResolvedAt` | `datetimeoffset` | Yes | Resolution timestamp used for reopen/auto-close eligibility. |
| `AutoCloseAt` | `datetimeoffset` | Yes | Scheduled auto-close threshold; other eligibility checks still apply. |
| `SlaBreached` | `bit` | No | Processed breach marker, not a replacement for live date comparison. |

Nonunique indexes `(BuildingId, Status, CreatedAt)`, `(UnitId, BuildingId)`, `(ReportedBy)`,
`(TechnicianId)`, `(CategoryId)`.
`CK_WorkOrder_Enums`: `Status BETWEEN 0 AND 7 AND Priority BETWEEN 0 AND 3`.
State transitions, reporter scope, category kind, technician role and deadlines
remain application rules.

Manager override clarification (2026-12-15): the exact scoped building manager
may select any distinct defined status and edit priority in any status.
Assigned requires an eligible technician. Entering Resolved sets ResolvedAt
and AutoCloseAt; leaving clears AutoCloseAt, retaining an existing ResolvedAt
only for Closed. Closing without prior resolution does not invent a timestamp.
For resolved priority edits, AutoCloseAt remains anchored to ResolvedAt and
the current policy's minimum seven-day reopen window. Other-role rules and
the existing SQL schema are unchanged.

### History (StatusHistory)

Append-only status history, distinct from structured audit.

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `WorkOrderId` | `uniqueidentifier` | No | FK -> WorkOrders.Id. |
| `Status` | `int` | No | Resulting WorkStatus after transition. |
| `ActorId` | `uniqueidentifier` | Yes | Soft reference to Accounts.Id; null for system transition. |
| `At` | `datetimeoffset` | No | Transition time. |

Nonunique index `(WorkOrderId)`. No old-status, reason or assignee snapshot column.
`CK_History_Status`: `Status BETWEEN 0 AND 7`.

### Comments (WorkComment)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `WorkOrderId` | `uniqueidentifier` | No | FK -> WorkOrders.Id. |
| `AuthorId` | `uniqueidentifier` | No | Soft reference to authenticated Accounts.Id. |
| `Text` | `nvarchar(4000)` | No | Resident-visible comment within order authorization. |
| `At` | `datetimeoffset` | No | Comment time. |

Nonunique index `(WorkOrderId)`.

### Notes (InternalNote)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `WorkOrderId` | `uniqueidentifier` | No | FK -> WorkOrders.Id. |
| `AuthorId` | `uniqueidentifier` | No | Soft reference to authenticated Accounts.Id. |
| `Text` | `nvarchar(4000)` | No | Staff-only note; separate API checks, not resident detail content. |
| `At` | `datetimeoffset` | No | Note time. |

Nonunique index `(WorkOrderId)`. Separate table/read path preserves visibility
separation; database table access alone does not implement end-user permissions.

### Attachments (Attachment)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `WorkOrderId` | `uniqueidentifier` | No | FK -> WorkOrders.Id. |
| `UploadedBy` | `uniqueidentifier` | No | Soft reference to uploader Accounts.Id. |
| `ContentType` | `nvarchar(20)` | No | Validated media type; API accepts PNG/JPEG with signature checks. |
| `Content` | `varbinary(max)` | No | Private photo bytes, not a public file URL. |

Nonunique index `(WorkOrderId)`.
`CK_Attachment_Size`: `DATALENGTH(Content) BETWEEN 1 AND 2097152`.
SQL does not enforce media signature or a three-attachment limit per order.

## M5: utilities and billing

### Meters (Meter)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `BuildingId` | `uniqueidentifier` | No | FK -> Buildings.Id. |
| `UnitId` | `uniqueidentifier` | Yes | With BuildingId, composite FK -> Units(Id, BuildingId); null means building-level/shared meter. |
| `SerialNumber` | `nvarchar(60)` | No | Globally unique serial identifier. |
| `Utility` | `nvarchar(30)` | No | Normalized configured utility name; no FK to ConfigurationEntries. |
| `UnitOfMeasure` | `nvarchar(20)` | Yes | Explicit measurement label, such as m3/kWh; null only for uncompleted legacy details. |
| `InstalledOn` | `date` | Yes | Actual installation date; null for unknown legacy dates, never inferred from creation. |
| `RetiredOn` | `date` | Yes | Final operating date; history retained, later readings rejected. |

Unique index `(SerialNumber)`; nonunique `(BuildingId)`, `(UnitId, BuildingId)`.
`CK_Meter_Details` permits both new details null or requires a non-space
measurement label, installation date and retirement on/after installation.
API validation additionally rejects whitespace, future installation and readings
before installation; it protects measurement units and installation dates against
existing readings under the building lock. Final-reading and issued-boundary
retirement rules remain application checks. New creation requires both details;
older update requests may omit both without clearing known values.

### Readings (MeterReading)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `MeterId` | `uniqueidentifier` | No | FK -> Meters.Id. |
| `Date` | `date` | No | Reading date, unique per meter. |
| `PeriodFrom` | `date` | Yes | Closing-period start, required for new API submissions; unknown on retained legacy readings. |
| `PeriodUntil` | `date` | Yes | Closing-period end; permits a reading on this boundary. |
| `Value` | `decimal(18,4)` | No | Original nonnegative cumulative reading; never overwritten by a correction. |
| `Photo` | `varbinary(max)` | Yes | Optional immutable private PNG/JPEG, at most 2 MiB; excluded from JSON and application audit. |
| `PhotoContentType` | `nvarchar(20)` | Yes | Server-derived `image/png` or `image/jpeg`; nullable list metadata, not client authority. |

Unique index `(MeterId, Date)`; `CK_Reading_Value`: `Value >= 0`.
Unique filtered index `(MeterId, PeriodFrom, PeriodUntil)` where both period
columns are nonnull. `CK_Reading_Period` permits both null for retained history,
otherwise requires `PeriodFrom < Date <= PeriodUntil` and a 1–366 day period.
Non-identical period overlap, including a legacy dated reading inside the
requested closing window, is an API cross-row check under the building lock.
The SQL unique index does not itself prohibit differently bounded overlaps.
Append-only. Future-date, monotonic, retirement and issued-boundary checks
are application rules, not SQL cross-row constraints.
`CK_Reading_Photo` requires both photo fields null or both present, byte length
1–2,097,152 and an allowlisted media type. Content signature/container checks
are API rules, not SQL image decoding. The existing append-only guards cover
both fields. The photo migration does not backfill history; downgrade refuses
populated photos. Reading-list projections fetch media metadata, not blobs.

### ReadingCorrections (MeterReadingCorrection)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `ReadingId` | `uniqueidentifier` | No | FK -> Readings.Id. |
| `Sequence` | `int` | No | Positive append-only correction order within reading. |
| `PreviousValue` | `decimal(18,4)` | No | Effective reading before this correction. |
| `Value` | `decimal(18,4)` | No | New effective cumulative reading. |
| `Reason` | `nvarchar(500)` | No | Required explanation, manager-only history; redacted from generic audit. |
| `At` | `datetimeoffset` | No | Correction time. Actor is recorded in correlated audit, not a separate correction ActorId. |

Unique index `(ReadingId, Sequence)`.
`CK_ReadingCorrection_Value`: `Value >= 0 AND PreviousValue >= 0 AND
Sequence > 0 AND LEN(LTRIM(RTRIM(Reason))) > 0`.
Append-only. Latest sequence supplies effective value; none means original.
Sequence continuity, expected-sequence concurrency and issued-period protection
are enforced by the API under the building lock.

### Tariffs (Tariff)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `BuildingId` | `uniqueidentifier` | No | FK -> Buildings.Id. |
| `Utility` | `nvarchar(30)` | No | Configured normalized utility name; no configuration FK. |
| `EffectiveFrom` | `date` | No | Inclusive start; next tariff's start supplies the effective end. |
| `Rate` | `decimal(18,4)` | No | Nonnegative consumption rate. |

Unique index `(BuildingId, Utility, EffectiveFrom)`.
`CK_Tariff_Rate`: `Rate >= 0`. Append-only. No explicit Until or currency column.

### BillingRuns (BillingRun)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `BuildingId` | `uniqueidentifier` | No | FK -> Buildings.Id. |
| `From` | `date` | No | Inclusive billed-period start. |
| `Until` | `date` | No | Exclusive billed-period end; boundary readings are required on both dates. |
| `SharedCost` | `decimal(18,4)` | No | Nonnegative shared charge input to allocation. |
| `Allocation` | `int` | No | AllocationMethod ordinal. |
| `IssuedAt` | `datetimeoffset` | No | Issuance time; this table represents issued runs, not editable previews. |
| `DueDate` | `date` | No | Statement payment due date for the run, at/after Until. |
| `InputFingerprint` | `nvarchar(64)` | Yes | Normalized shared/named expenses, allocation and resolved due-date retry identity; null for historical runs. Not an ETag or full provenance ledger. |

Unique index `(BuildingId, From, Until)`.
`CK_Billing_Dates`: `Until > From AND SharedCost >= 0 AND DueDate >= Until`.
`CK_Billing_Allocation`: `Allocation BETWEEN 0 AND 1`.
Append-only. Overlapping but non-identical periods and changed retries require
application checks; exact-period uniqueness alone does not prevent overlaps.

### Statements (Statement)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `BillingRunId` | `uniqueidentifier` | No | FK -> BillingRuns.Id. |
| `UnitId` | `uniqueidentifier` | No | FK -> Units.Id; billed unit snapshot. |
| `HouseholdId` | `uniqueidentifier` | No | FK -> Households.Id; billed household snapshot, not today's tenant lookup. |
| `Total` | `decimal(18,4)` | No | Issued sum of rounded charge lines. |
| `Overdue` | `bit` | No | Mutable scheduler processing marker; not recomputed unpaid balance. |

Unique index `(BillingRunId, UnitId)`; nonunique `(UnitId)`, `(HouseholdId)`.
Financial/ownership identity is immutable; Overdue can change. Total-versus-line
sum, same-building ownership and overpayment are application invariants.
No persisted currency, balance, lease FK or preview fingerprint.

**List projection (2026-12-23):** API `issuedAt` reads BillingRuns.IssuedAt
through BillingRunId; `balance` derives Total + SUM(StatementAdjustments.Amount)
- SUM(Payments.Amount), using zero for empty sums. These are response fields,
not new columns or denormalized balance copies. Negative balances retain credit
meaning. Existing keys, indexes, nullability and ERD relationships are unchanged.

**BE-C08 (2026-12-22):** overdue marking and simulated payments share the
statement-row guard. The worker rechecks the balance after locking, so a
previously selected statement paid in the meantime is skipped. `Overdue`
does not automatically clear after a later payment; balance/status reads
still derive settlement from payments. No column/type/constraint changes.

### StatementLines (StatementLine)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `StatementId` | `uniqueidentifier` | No | FK -> Statements.Id. |
| `Description` | `nvarchar(160)` | No | Issued rendered charge label (rent, shared cost or utility); historical snapshot. |
| `Amount` | `decimal(18,4)` | No | Issued rounded charge amount. |

Nonunique index `(StatementId)`. Append-only. No tariff, reading, quantity or
rate FK/column; do not present this as a complete calculation-provenance ledger.

### Payments (SimulatedPayment)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `StatementId` | `uniqueidentifier` | No | FK -> Statements.Id. |
| `ActorId` | `uniqueidentifier` | No | Soft reference to authenticated Accounts.Id; also scopes idempotency. |
| `IdempotencyKey` | `uniqueidentifier` | No | Caller-supplied retry key; API rejects empty GUID. |
| `Amount` | `decimal(18,4)` | No | Positive amount with at most two nonzero fractional digits. |
| `At` | `datetimeoffset` | No | Recorded payment time. |
| `PaymentDate` | `date` | Yes | Manager-supplied or fake-provider date; unknown for legacy rows, not inferred from At. |
| `Method` | `nvarchar(30)` | Yes | Nonblank manager method or Simulation; unknown for legacy rows. |
| `Reference` | `nvarchar(120)` | Yes | Nonblank descriptive receipt reference; not unique. Redacted from application audit. |

Unique index `(ActorId, IdempotencyKey)`; nonunique `(StatementId)`.
`CK_Payment_Amount`: `Amount > 0 AND Amount = ROUND(Amount, 2)`.
Append-only simulated entries, not bank transactions. API locks and sums prior
payments to reject overpayment and conflicting retries; balance is derived.
`CK_Payment_Metadata` requires either all three new fields null or all supplied
with nonblank method/reference. Future dates and role-required metadata are
API rules. No provider credentials or real transaction identifiers are needed.

### StatementAdjustments (StatementAdjustment)

Includes the common Id/Version columns.

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `StatementId` | `uniqueidentifier` | No | Restrictive FK -> Statements.Id; immutable billed identity. |
| `ActorId` | `uniqueidentifier` | No | Restrictive FK -> Accounts.Id; authenticated scoped manager. |
| `IdempotencyKey` | `uniqueidentifier` | No | Unique with ActorId; nonempty enforced by API. |
| `Amount` | `decimal(18,4)` | No | Signed, nonzero two-decimal adjustment. |
| `Reason` | `nvarchar(500)` | No | Required nonblank explanation, visible within statement scope; redacted in audit. |
| `At` | `datetimeoffset` | No | UTC recording instant. |

Unique `IX_StatementAdjustments_ActorId_IdempotencyKey (ActorId, IdempotencyKey)`
also serves the ActorId FK. Nonunique `IX_StatementAdjustments_StatementId
(StatementId)` supports history/sums. Both ascending, no INCLUDE/filter.
`CK_Adjustment_Details` checks nonzero/two-decimal Amount and nonblank trimmed
Reason. EF and SQL UPDATE/DELETE guards make rows append-only. The insert audit
trigger is set-based, validates session attribution and redacts Reason.
API statement locking enforces nonnegative adjusted charges; that aggregate
rule is not a SQL CHECK. Payments can exceed later corrected charges, exposing
a credit owed without refunding or overwriting history.

`dbo.StatementBalances` retains original Total, adds AdjustmentTotal and
AdjustedTotal, and subtracts independently aggregated payments for Balance.
Existing inline TVFs retain their original explicit column contracts and
scoping predicates while using the revised Balance. A SQL view/TVF is not
an API authorization grant.

## M6: communications and delivery

### Announcements (Announcement)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `BuildingId` | `uniqueidentifier` | No | FK -> Buildings.Id. |
| `FloorId` | `uniqueidentifier` | Yes | With BuildingId, composite FK -> Floors(Id, BuildingId); null means no floor restriction. |
| `TargetRole` | `int` | Yes | Optional Role ordinal; audience, not an authorization grant. |
| `Title` | `nvarchar(160)` | No | Notice title. |
| `Body` | `nvarchar(4000)` | No | Notice content. |
| `PublishAt` | `datetimeoffset` | No | Earliest scheduled publication time. |
| `ExpiresAt` | `datetimeoffset` | No | Natural expiry boundary. |
| `Published` | `bit` | No | Worker processed publication. |
| `Expired` | `bit` | No | Expired or explicitly withdrawn; not purely a calculated time predicate. |

Nonunique indexes `(BuildingId)`, `(FloorId, BuildingId)`.
`CK_Announcement_Dates`: `ExpiresAt > PublishAt`.
`CK_Announcement_Role`: `TargetRole IS NULL OR TargetRole BETWEEN 0 AND 3`.
Published-audience edits, role eligibility, current visibility and withdrawal
semantics are API/worker rules, not a full Draft-to-Archived status column.

### Outbox (OutboxMessage)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `Key` | `nvarchar(200)` | No | Unique business-event/recipient deduplication key. |
| `Kind` | `nvarchar(100)` | No | Event label used for in-app delivery. |
| `ResourceId` | `uniqueidentifier` | No | Polymorphic resource selected by Kind; no FK. |
| `RecipientId` | `uniqueidentifier` | No | Soft reference to Accounts.Id; no FK. |
| `CreatedAt` | `datetimeoffset` | No | Enqueue time in the business transaction. |
| `DeliveredAt` | `datetimeoffset` | Yes | Null until worker commits inbox creation; otherwise delivery time. |

Unique index `(Key)`; nonunique `(CreatedAt ASC, Id ASC)` filtered to
`DeliveredAt IS NULL`, including Key, Kind, ResourceId, RecipientId,
DeliveredAt and Version. DB-C05 replaces the former unfiltered DeliveredAt
index; delivery removes only the index entry, not retained data.
See [measured plans and trade-offs](index-tuning.md).
No separate notification FK:
worker assigns `Notifications.Id = Outbox.Id` by convention. No external
email/Teams payload or transport is modeled.

For M3-06, `Kind = lease.expiring` uses
`Key = lease-expiry:{leaseId}:{accountId}` and the lease as `ResourceId`.
The recipient is an existing eligible manager/admin or an enabled,
non-deleted same-building resident whose membership overlaps the remaining
lease period, including upcoming membership. It is an application query
rule, not a new SQL constraint. The date is not part of the key, so changing
the end date does not resend a notice to the same account. Enqueueing and
inbox delivery retain the existing worker transaction. One SQL query
discovers at most 100 distinct upcoming leases with a missing recipient key,
ordered by lease ID (BE-C08, 2026-12-22), using the
existing unique outbox key. The worker reuses the query under the guards
for each candidate unit before enqueueing. No columns change.

Auto-close keys now include `WorkOrders.ResolvedAt` UTC ticks:
`auto-close:{workOrderId}:{resolutionUtcTicks}`. Repeat execution of one
resolution does not duplicate its event; a new manager reopen/resolve cycle
can close and notify again. Existing keys/inbox history are retained without
backfill. SLA, overdue and announcement key formats do not change.
Committed per-run counts/times are internal return/log fields, not another
table or a JSON column; no ERD or generated model changes are required.

### Notifications (Notification)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `UserAccountId` | `uniqueidentifier` | No | FK -> Accounts.Id; inbox owner. |
| `Kind` | `nvarchar(160)` | No | Delivered event label. |
| `ResourceId` | `uniqueidentifier` | No | Polymorphic reference resolved by Kind; no resource FK. |
| `At` | `datetimeoffset` | No | Delivery/inbox creation time, not necessarily original event time. |
| `Read` | `bit` | No | Owner-controlled read/unread state. |

Nonunique `(UserAccountId ASC, At DESC, Id ASC)` including Kind, ResourceId,
Read and Version; DB-C05 replaces the former account-only index. The leading
account key still supports the FK and account-scoped reads. Read/rowversion
updates maintain included values. See [measured plans](index-tuning.md).
Notification PK convention supports outbox
replay safety; no unique resource/kind/account tuple is declared.

## M7: audit and reporting

### Audit (AuditEntry)

| Column | SQL type | Null | Meaning / reference |
|---|---|---|---|
| `ActorId` | `uniqueidentifier` | Yes | Soft reference to Accounts.Id; null for system/anonymous/unknown identities. |
| `BuildingId` | `uniqueidentifier` | Yes | Verified operation building scope, soft reference with no FK; null for unscoped events. |
| `Action` | `nvarchar(80)` | No | Semantic operation label, e.g. sign-in or work-order transition category. |
| `ResourceId` | `uniqueidentifier` | No | Primary entity or attempted-operation GUID interpreted with EntityType/action; no universal FK. |
| `At` | `datetimeoffset` | No | UTC event time, normalized by capture. |
| `CorrelationId` | `nvarchar(100)` | No | Request/job correlation value; shared across related records, **not unique** and not an FK. |
| `EntityType` | `nvarchar(80)` | No | Primary entity type or operation-attempt classification; Unknown for unbackfilled history. |
| `ActorType` | `nvarchar(20)` | No | Account/System/Anonymous/Unknown classification. |
| `Outcome` | `nvarchar(20)` | No | Success/Failure/Unknown. Does not imply a failed operation committed its changes. |
| `ChangesJson` | `nvarchar(max)` | No | Allowlisted before/after change set or explicit structured operation/failure context; no SQL JSON CHECK. |

Nonunique index `(BuildingId, At)`. Append-only, with no ActorId, BuildingId
or ResourceId FK. Administrator global scope includes unscoped records;
managers require their explicit building. Actor display names are joined from
current Accounts/People, not persisted in audit. Metadata search excludes
ChangesJson. See [audit architecture](audit-capture.md).

**SEC-10 context (2026-12-18):** `access.denied` classifies previously unannotated
401/403 failures as `OperationAttempt`; annotated failures retain their action.
`ChangesJson.endpoint` is the developer-defined route template, not a concrete
path, query string or body. Existing status/code/committed fields remain.
No new column, key, index, SQL constraint or field containing personal data is
added; these JSON/action rules are application enforcement, not SQL checks.

Dashboards use DashboardPreferences for presentation and derived SQL
aggregates for data. There is no separate dashboard-balance, CSV-export,
audit-filter-option or report table.

## Cross-table protections and current limits

The [ERD integrity section](data-model.md#application-only-references-and-integrity-boundaries)
lists every application-only reference and ancestor-equality boundary.
The [normalization register](data-model.md#denormalization-snapshots-embedding-and-trade-offs)
documents repeated scope keys, snapshots, derived fields and JSON/binary storage.

SQL immutability triggers and EF guards cover Audit, History, Readings,
ReadingCorrections, Tariffs, BillingRuns, StatementLines and Payments.
Statements preserve issued identity/ownership/total while allowing Overdue.
These controls do not certify arbitrary SQL inserts, provide SQL row-level
security, or replace application transactions/authorization. EF migration
history and ASP.NET Data Protection key files are infrastructure outside the
33-table domain dictionary; key files reside in their persistent volume.

Maintain this file together with the ERDs, migrations, mappings and affected
access patterns in every design change. Distinguish application validation,
EF metadata and actual SQL constraints; never add a diagram edge just because
a GUID column resembles a foreign key.
