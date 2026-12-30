# DB-C04: migrations and reproducible synthetic seed

Hosted App Service delivery uses a separate, one-shot migration command
with federated SQL authentication, not runtime API database permissions.
See the [hosted deployment runbook](../operations/app-service-delivery.md)
for the approved migration boundary, opt-in and recovery checks.

Part of [DB-C04 (#111)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/111)
and [PX-08 (#198)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/198).
See the [spec](../specs/db-c04-migrations-and-seed.md) and
[proposed initialization decision](../adr/009-controlled-database-initialization.md).

## M3-08 private lease documents (2026-12-29)

M3-08 adds `20261229194605_LeaseDocuments` with a private table, restrictive
foreign keys, size and uniqueness constraints and an immutable trigger.
No existing rows or seed fixtures are rewritten. Down refuses to drop
populated documents without an approved archive and downgrade plan. The
existing separate initializer applies the migration before the updated API;
no retained or hosted database was authorized for local validation.

## Immutable migration source formatting

Integrated migration source must remain byte-for-byte unchanged, including
encoding and line endings. The append-only check in
[`Test-MigrationPolicy.ps1`](../../scripts/Test-MigrationPolicy.ps1) applies
even to formatting-only edits.

The root [`.editorconfig`](../../.editorconfig) preserves UTF-8 with BOM and
the default LF endings for the six existing migration source files named explicitly in its
legacy-encoding rule. These files remain subject to C# whitespace validation;
they are not excluded from the formatter. All other C# files, including new
migrations, retain the default UTF-8 without BOM and LF convention. Do not
normalize an integrated migration or extend the legacy rule to new migrations.
Run both the migration-policy check against the current integration target and
the complete formatting selection against the release target before promotion.
This source-format convention changes no migration operation, schema, seed,
API contract, data-model relationship or dictionary entry.

## Selected M5 additive migrations (2026-12-22)

`20261222231917_BillingTermsAndAdjustments` adds default-30 PaymentDueDays,
nullable run InputFingerprint, and append-only StatementAdjustments with
restrictive FKs, checks, retry/history indexes and redacting insert audit.
It alters the reconciliation view from the unchanged, integrated DB-C06
migration; payment/adjustment aggregates remain independent. Down restores
the original view column contract but refuses when terms differ from default,
fingerprints exist, or adjustments would be lost.

`20261222233608_SimulatedPaymentDetails` adds nullable payment date/method/
reference with all-or-none metadata CHECK. Existing rows/recording timestamps/
versions remain unchanged; no receipt or date is fabricated. Down refuses
when any receipt metadata exists. Both migrations use the existing initializer
and privilege boundary; no retained or hosted database migration is authorized.

### M5 validation seed alignment (2026-12-23)

Fresh synthetic demo meters include `m3` and an installation date preceding
their first reading. Each synthetic boundary reading closes its explicit
preceding monthly period. Fresh historical demo runs use the building's
30-day default payment term. The latest completed month remains unissued for
preview/issue validation; payment receipts and adjustments remain engineer-run
actions rather than fabricated financial history.

Repeat seeding remains a no-op. Deployment retains existing fixture progress,
credentials, issued due dates and legacy unknown metadata; it never invents
historical values or resets the database to match a fresh fixture. These seed
changes do not change the API contract or require another schema migration.

### M5-02 reading periods

`20261222230509_ReadingPeriods` adds nullable period dates and a filtered unique
`(MeterId, PeriodFrom, PeriodUntil)` index. Retained dates, values, rowversions
and reading IDs are unchanged. SQL enforces paired metadata, the closing-date
boundary and a 1–366 day span; the API additionally rejects differently bounded
overlaps under the building lock. Existing date uniqueness remains in place.
Down refuses to discard populated period metadata. No seed reset is needed.

### M5-01 explicit meter details

`20261222214548_MeterDetails` adds nullable `Meters.InstalledOn` and bounded
`UnitOfMeasure`, with a paired-value/retirement-order CHECK. Existing IDs,
readings, meter versions and unknown metadata are retained; there is no
invented installation-date backfill or reset/reseed requirement. It inserts
cold-water, hot-water and heating catalog entries only when the matching
utility name does not already exist, preserving existing IDs/enabled choices.
The model's default seed entries represent clean databases, not permission
to overwrite administrator configuration on upgrade.

Down refuses when meter details are populated, rather than silently losing
them; use an explicitly reviewed archive/downgrade plan. It removes only the
new default catalog IDs and columns, not historical meter or reading rows.
This migration does not authorize applying changes to the retained local
application or any hosted database.

## DB-C06 reconciliation objects (2026-12-22)

`20261222193000_StatementReconciliationObjects` creates `dbo.StatementBalances`
and two dependent inline table-valued functions; the [object contract](programmable-data-objects.md)
records their exact semantics and SQL-backed acceptance evidence. It changes no
table/model/snapshot, data, index, runtime grant or integrated migration source.
The existing payment audit trigger is reused unchanged. The frozen target-model
designer retains the previous model. Nested DDL batches support EF-generated
idempotent scripts, tested twice against populated data.

Down drops only these three new reporting objects in dependency order; it
preserves financial rows, rowversions and audit records. Consumers of the objects
must stop using them before downgrade. Upgrade/down/re-upgrade and empty database
tests run in disposable SQL; no retained or hosted database is migrated here.
Existing migration-identity/schema-lock review and hosted approved-batch gates
remain in force. No new seed, reseed, backfill or schema grant is required.

## DB-C05 query indexes (2026-12-22)

`20261222122228_NotificationQueueIndexes` replaces two nonunique indexes:
the account-only Notifications index becomes an ordered covering account/time/ID
index; the full Outbox DeliveredAt index becomes a covering creation-time/ID
index filtered to pending rows. It changes no business data, unique key,
FK/check, trigger, seed or runtime privilege. Existing migration files remain
byte-for-byte unchanged. Down recreates the former indexes; isolated SQL tests
compare full retained rows/rowversions through upgrade, downgrade and re-upgrade.
The [indexing note](index-tuning.md) contains exact definitions, paired actual
plans and the opt-in evidence command.

Index builds/drops require schema locks and space/log capacity; no online
rollout guarantee is made. Use the existing reviewed initializer and maintenance
window. This does not expand the hosted approved-batch boundary or authorize
running migrations against a retained/hosted database during development.

## M2-02 manual availability (2026-12-15)

`20261215191500_UnitAvailability` adds nullable nvarchar(500)
`Units.UnavailableReason` and its non-space CHECK. No backfill, reset or reseed
is required: existing units remain without a manual marker, and their IDs,
layout, relationships and rowversions are retained. Current seed paths leave
the reason null and repeat seeding preserves subsequent edits.
Derived occupancy/repair states are not migration data or stored columns.
Down removes the reason column and therefore loses manual marker/reason data;
it is not a harmless rollback. See the retained-inventory upgrade and
pending-model checks in MigrationSeedTests.

## M1-03 required person contacts (2026-12-14)

Deletion follow-up (2026-12-15): `20261215153716_PersonDeletion` adds nullable
`People.DeletedAt` with no backfill or destructive change. Existing contacts,
identities and all relationship/history rows remain intact and active by default.
Deletion later records the timestamp, disables the account and revokes sessions
through application logic. All seed constructors naturally leave DeletedAt null;
existing seed markers preserve deletion, edited contacts, disabled logins and
scenario progress on rerun. No reset/reseed is needed or permitted for deployment.
Rolling this migration down loses deletion markers; do not treat rollback as a
supported contact restore or re-enable disabled accounts automatically.

`20261214210119_PersonContacts` is an additive upgrade: add nullable bounded
columns, backfill, make them NOT NULL, then enforce `CK_Person_Contact`.
For this synthetic-data project only, existing people receive
`person-{lowercase-id-without-hyphens}@example.invalid` and the reserved
fictional `+1 202-555-0100`. These are placeholders, not actual contact details
or email-delivery targets. IDs, accounts, credentials, roles, memberships and
scenario progress are retained. Rerunning migrations does not overwrite edited
contacts; rolling this migration down removes the two contact columns/data.

`SyntheticContacts` supplies identical conventions to bootstrap, demo,
role-test, dashboard-test and integration fixtures. Existing seed markers and
idempotent early returns remain unchanged: repeat seeding must not reset edited
contacts or in-progress scenarios. On every required-field/model change,
review all five fixture paths, update the model/snapshot/migration and docs
together, then verify clean initialization, an upgrade preserving links and
repeat seeding. Never reset a retained database to make a new constraint pass.
Use verified contacts and a reviewed backfill plan before adapting this
synthetic-only migration to a real-data deployment.

See [MigrationSeedTests](../../backend.Tests/MigrationSeedTests.cs) and
[identity integration tests](../../backend.Tests/PersonIdentityTests.cs).

## Run from source or matching Release images

Use the existing Rancher prerequisites and HTTPS setup in the
[README](../../README.md#start-locally). Keep passwords in private configuration,
never in command arguments, screenshots, scripts, or source control. Set:

| Private setting | Purpose |
|---|---|
| `MSSQL_SA_PASSWORD` | SQL container and one-shot migrator only |
| `MSSQL_APP_PASSWORD` | 16-128 characters; mounted as `application_password` |
| `DEMO_PASSWORD` | 12-128 characters for seeding; may remain empty when not seeding; mounted as `demo_password` |
| `DEMO_REFERENCE_DATE` | Optional `yyyy-MM-dd`; default is UTC today on first seed |
| `DEMO_RANDOM_SEED` | Integer; default `42` |

For existing credentials, follow the [SEC-08 rotation runbook](../operations/secret-rotation.md).
Changing a mounted password, rerunning initialization or reseeding does not
rotate an existing SQL login or local account. Preserve retained data and
coordinate the issuer change with the consumer secret source and verification.

For identical business data, use the same reference date, random seed, and code
revision on independent empty databases. SQL rowversions and salted password
hashes intentionally differ. The reserved fixture IDs and logical values do not.
Record the reference date used for jury replay.

```powershell
.\scripts\Deploy-Rancher.ps1 -Seed
```

The seed provides Radu's administrator account. Add `-Bootstrap` only when a
separate initial administrator is wanted on an uninitialized database. To
use a matching published frontend/backend pair, configure `RELEASE_IMAGE_PREFIX`
and `RELEASE_TAG`, then run:

```powershell
.\scripts\Deploy-Rancher.ps1 -PublishedImages -Seed
```

Bash uses `bash scripts/deploy-rancher.sh --seed` (plus `--published-images`
for tagged images). The pipeline runs this same seed code, not a second dataset.

The order is SQL readiness -> `migrate --migrate --provision-app-login --exit`
-> successful initializer exit -> API readiness -> website readiness -> explicit
seed. `docker compose up --build` alone applies schema changes but never inserts
demo rows. A failed migration/provisioning step prevents API startup.

**Release distinction:** Release is the versioned image delivery path, not an
instruction to change `ASPNETCORE_ENVIRONMENT` to `Release`. Tagged demo images
continue to use `Development` + `Local`. Production/Entra seeding remains blocked;
production local-password authentication is not enabled by this feature.

## Dataset and accounts

[DemoSeedData.cs](../../backend/Shared/DemoSeedData.cs) is the authoritative seed
script, invoked by `backend --seed --exit`. Its single serializable transaction
adds the entire fixture or nothing. It does not modify existing business rows.
The older small `SeedData.SeedAsync` fixture remains for isolated pre-existing
API regression tests; it is no longer the operator-facing `--seed` command.

| Fixture | Initial seeded content |
|---|---|
| Buildings and layout | Aurora Residence and Cedar Residence, each with contact/status; six original floors plus basement/roof levels, 30 non-common units and four common areas per building; all four UnitType values and room counts |
| Occupancy | 60 households, 120 resident people plus three staff people; one lease and occupancy per unit |
| Signature apartment | Aurora Residence, floor 4, apartment 4B; Ana belongs to its household |
| Utilities | 60 water meters, increasing readings at 14 monthly boundaries, one effective water tariff per building |
| Billing | 24 historical building runs, 720 statements with reconciling rent/water/shared-cost lines |
| Maintenance | 300 orders, all eight `WorkStatus` values; a Submitted apartment-leak example in 4B |

| Login | Persona / role | Scope |
|---|---|---|
| `ana` | Ana / Resident | Aurora Residence; household membership restricts access to 4B |
| `mihai` | Mihai / BuildingManager | Both demo buildings |
| `ioana` | Ioana / Technician | Both demo buildings; execution still requires assignment |
| `radu` | Radu / Administrator | Platform administration; no manager-role bypass is added |

All four initially use the explicitly supplied demo password, hashed separately.
Existing local credentials and lockout state are never reset by repeat seeding.
The audit marker records seed version, random seed, and reference date. A repeat
is a no-op; an explicitly different reference date or random seed fails. Reserved
building/identity collisions fail instead of adopting or overwriting them.
**M2-01 (2026-12-13):** expanded fixture version 2 totals 60 non-common units
plus eight common areas (Stairwell, Basement, Elevator and Roof per building).
The final three non-common units in each building exercise Commercial, Storage
and Parking; the remaining 54 are Apartments. All original non-common IDs,
leases, readings, charges and Aurora 4B are retained for scenario replay.
The older small integration-test fixture also includes contact/status/type/rooms.
An existing version-1 demo marker now fails with a fresh-disposable-database
instruction; seeding never overwrites existing progress or upgrades a fixture
in place. Schema upgrades preserve inventory and unknown new unit fields as null.
Following the engineer's building-status clarification, new demo data records
Aurora as Active and Cedar as Inactive.

**M2-03 (2026-12-16):** fresh demo fixture version 3 additionally makes the
buildings' persisted rectangle layouts different. Aurora keeps its horizontal
five-unit rows. Cedar uses a two-row layout, a side-column stairwell, a
second-row elevator, and different basement/roof shapes. Every floor has stored
unit/common-area geometry; dimensions are diagram units, independent of `Area`.
The 16 floor IDs, 68 inventory IDs, Aurora 4B, random-call sequence and all
nongeometry fixture data remain stable. Layout coordinates now participate in
the seed reproducibility fingerprint.

Repeat version-3 seeding remains a no-op, including after layout edits. Version-1
and version-2 markers are refused with a new-disposable-database instruction;
existing layouts and progress are never upgraded/reset by seeding. To inspect
the new synthetic layouts, initialize a separate disposable database/Compose
project. Do not delete retained volumes or reseed the ordinary application.
Normal schema migration/startup does not require the new seed and does not
change existing geometry. See the [M2-03 verification record](../testing/m2-03-floor-layout-data.md).

`BuildingStatusOptions` is an additive upgrade after `PropertyInventory`.
It preserves the existing column and changes only the original Cedar
`Under refurbishment` fixture value when its reserved ID/name and v2 audit
marker match. It does not rerun seeding or reset credentials, billing or repairs.
Any other value outside exact Active/Inactive (including the earlier
`Not recorded` backfill) stops migration with a classification error.
Before retrying, an authorized administrator must classify each affected
building explicitly using its exact ID and an approved business state; do not
bulk-default unknown buildings to Active. The migration then enforces the closed
domain and an Active SQL default for new rows. Omitted API updates retain status.
Downgrading restores the prior nonblank check/default but cannot recover an
earlier descriptive status that was explicitly classified.
Other existing buildings are allowed, so global row counts can exceed the
minimums. No reset/delete command is supplied; use a separately named disposable
database/Compose project for a fresh replay, never delete an existing volume.

## Signature scenario replay

For the seed's reference month `M`, historical statements cover `[M-13, M-1)`
as 12 complete months. Readings cover all boundaries through `M`. The most recent
completed month `[M-1, M)` is deliberately unissued.

1. Sign in as Ana and submit a leak for Aurora 4B, upload a synthetic PNG photo,
   and verify the floor-4 map's active-work marker.
2. Sign in as Mihai, triage, set priority, and assign Ioana.
3. Sign in as Ioana, start the repair, add a staff-only note and a public comment,
   then resolve it. Ana cannot read staff notes and can confirm closure. Check
   the personal notification inboxes after the normal worker delivers updates.
4. As Mihai, preview `[M-1, M)` using shared costs `300`, allocation `Equal`,
   and due date `M+14 days`. All 30 Aurora units have covering leases, tariff,
   and exact meter boundaries. Issue after preview.
5. Ana sees her 4B statement and can submit a simulated payment. Reusing the
   issuance inputs or the payment key does not duplicate financial records.

The FE-C11 Playwright suite drives both scenarios through the local website
and its API proxy. It uses separate browser contexts and real cookie sessions,
not test-auth headers. Install locked frontend dependencies and Chromium first
(`npm ci` and `npm exec -- playwright install chromium` from `frontend`):

```powershell
$env:SIGNATURE_BASE_URL = 'http://localhost:8090'
npm --prefix frontend run test:e2e -- signature-scenarios.spec.ts
```

M5 integration update (2026-12-23): the separate `billing-prerequisites.spec.ts`
also consumes the reserved Aurora month. Do not run that file and Scenario B
against the same database. Run M5 on a second freshly seeded disposable fixture.
CI automates this: `Test-SignatureScenarios.ps1` runs the other scenarios with
`-ExcludeScenarioFile billing-prerequisites.spec.ts` and its explicit disposable
project; the next required step recreates only that guarded CI project and runs
M5. Backend restarts alone do not reset issued financial records. Never reset a
retained local or deployed database to prepare browser tests.

Supply `DEMO_PASSWORD` and the matching `DEMO_REFERENCE_DATE` through the process
environment. Run only on a freshly seeded disposable demo stack: the suite
creates a repair and issues/pays the reserved month. It verifies role/name
semantics and keyboard submission, not full WCAG or screen-reader conformance.
It verifies photo upload/download byte integrity, the active apartment map marker, personal
notification scoping, and normal background delivery of repair/billing/payment
notifications, with a bounded 90-second wait rather than bypassing the worker.

The [published-image smoke harness](../../scripts/Test-PublishedImages.ps1)
allocates its own database and dynamic loopback port, runs both scenarios,
and removes only its disposable project. The suite replays the exact
issuance and payment requests before checking that the outcomes and balance
are unchanged. `-LocalImages` tests an already-built
matching image pair without a registry pull. Default mode still requires a pull.

## Migration naming and review

Keep EF Core's versioned convention:
`<yyyyMMddHHmmss>_<DescriptivePascalCase>.cs`, with matching generated
`.Designer.cs` metadata and the updated model snapshot. Use a unique UTC
timestamp and a business description, for example `AddMeterCalibration`.
Generate migrations with the existing EF tools; do not hand-edit snapshots.
`ImmutableHistory.cs` is an existing attributed, hand-authored migration and is
the sole legacy filename/metadata exception, not a template for new changes.

Never edit/delete/rename a migration already integrated into a target branch or
shipped. Add a forward migration. Rebase conflicting unshipped migrations before
review and rerun clean-install plus upgrade tests. The
[policy check](../../scripts/Test-MigrationPolicy.ps1) validates naming, metadata,
unique timestamps, and append-only integrated history against the PR target.
Disabling Git rename detection makes renames visible as deletion plus addition.
Nine isolated policy regression cases exercise valid additions, malformed names,
missing metadata, duplicate timestamps, and integrated edits/deletions/renames,
including the legacy exception, without creating any commits.

Reviewers must check:

- Generated SQL, locks/duration, constraint validation, data loss, and compatibility
  with retained data and the previous application version.
- Backfill prerequisites, nullability/uniqueness changes, exact decimal behavior,
  foreign keys, immutable-history triggers, and the shared lease lock protocol.
- Backup/restore rehearsal, failure/transaction boundaries, post-change smoke
  validation, and a recovery plan. Do not assume a `Down` migration recovers
  deleted data; stop writers and restore a verified backup when forward repair
  cannot safely recover it.
- No synthetic/business inserts in deployment migrations. Existing configuration
  constants (SLA and utility/category lookups) remain schema-owned reference data.

No schema migration is necessary for DB-C04: it changes initialization, fixtures,
and verification, not the domain model. The ERDs, dictionary, DB-C03 constraints,
and concurrency-safe application lease writers remain unchanged. Demo leases are
inserted only for newly reserved units inside the fixture transaction.

## CI, upgrade evidence, and acceptance

On **every PR to preview or main**, the existing workflow runs the named
`Database migrations and reproducible seed` job without path filters. It:

1. Selects the latest reachable previous release tag (excluding a tag at HEAD)
   and records its final migration as the upgrade baseline.
2. Starts a uniquely named disposable SQL Server container/database, applies the
   entire migration chain, asserts no pending model/migration changes, seeds, and
   verifies volumes, state coverage, Aurora fixtures and reproducibility.
3. Separately creates the previous release schema with a retained linked building,
   floor, apartment, household, lease, billing run, statement and statement line,
   upgrades it, and checks relationships and financial amounts survive without
   inserting demo data.
4. Checks the limited application principal can write business data but cannot
   create/alter tables or delete immutable audit history.
5. Uploads TRX evidence. Any failed assertion, migration, seed, or command fails
   the job. The existing required backend check explicitly gates on its success,
   including a failed dependency rather than silently skipping the gate.

The Compose CI job also runs both signature scenarios over local HTTP. On tagged Release
publication the reused CI workflow runs, and the actual pulled image pair is
migrated, seeded, and replayed by the existing controlled delivery smoke step.

```powershell
.\scripts\Test-MigrationPolicy.ps1 -BaseRef origin/preview
.\scripts\Test-MigrationPolicy.Tests.ps1
.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~MigrationSeedTests'
.\scripts\Test-Backend.ps1 -KeepResults
```

Local test evidence is under ignored `artifacts/tests`. After an approved PR,
link the passing Actions run and the seed script above to issue #111. Repository
administrators can also require the new named migration check directly on both
branches; its dependency is already enforced by the existing backend gate.
No passing remote run is claimed for uncommitted local changes. Do not close
DB-C04/PX-08, mark board items Done, or claim deployed Release acceptance until
the required pipeline/release evidence and human review exist.

### Local verification (2026-12-10; not remote CI evidence)

Branch `db-c04-migrations-seed` starts at the preview revision in the spec.
At this original local-verification checkpoint the implementation was
intentionally uncommitted and unpushed; see the later follow-up below.

| Check | Observed result |
|---|---|
| Complete Release SQL-backed suite | 261 passed, 0 failed/skipped with ordinary auditing and analyzers; includes existing lease contention/integrity tests |
| Migration/seed cases in that suite | All 4 passed, including monthly continuity and linked financial retention; actual previous-release baseline `v0.1.0` / `20261202233726_MeterRetirement` |
| Patched Release-built local image pair and disposable HTTPS stack | All 11 migrations, login provisioning, PX-08 assertions; both expanded signature scenarios passed twice on the same database |
| Backend image scan | Existing CI-equivalent Trivy vulnerability/secret scan passed; no High/Critical findings detected |
| Local change-set secret scan | Gitleaks v8.30.1 passed, including new untracked source files |
| Migration policy | 10 conventionally named migrations plus the legacy attributed migration; all 9 policy regression cases passed |
| Rancher engine guard | All 7 regression cases passed |
| Configuration/scripts | YAML parsed with existing Prettier; PowerShell/Bash syntax and whitespace checks; LF checkout rule for the touched Bash startup script |

### Committed branch and follow-up evidence (2026-12-10)

After explicit authorization to commit, the implementation was committed as
`230695f2c8311ede377caee87bc326d083a0f8e0` on
`db-c04-migrations-seed-validation`, based on refreshed `origin/preview`
`cd887156ce43a368d1c16259c8f7db398028b061`.
The [hosted CI run](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/48651254636)
passed all five jobs: migrations/reproducible seed, frontend, Compose/signature
scenarios/image scans, secrets, and backend/SQL tests. This is branch CI evidence,
not proof that the change is merged or a Release tag was approved and delivered.
The unrequested PR was closed; creating or reopening a PR now explicitly
requires the engineer's permission in `AGENTS.md`.

The approved credential-source follow-up adds
[Windows DPAPI initialization/import](../../scripts/Initialize-LocalSecrets.ps1),
[bounded decryption](../../scripts/LocalSecrets.psm1), and
[native Windows regression tests](../../scripts/Test-LocalSecrets.ps1).
See the [secret runbook](../operations/secrets-and-identity.md#encrypted-windows-credentials).
It preserves legacy private configuration but offers `-RequireLocalSecrets`
to require encrypted storage without fallback. No real workstation credentials
or retained SQL databases were migrated automatically during implementation.
The [branch-only follow-up run](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/48654678870)
was successfully invoked with `workflow_dispatch` against commit
`15471035d6be2537b182e8f9fab434eef5c152d0`. All six jobs passed, including
the new Windows encrypted-credentials job and the backend gate requiring it.
No new/reopened PR, default-branch change, merge, or release tag was used to
obtain this evidence.

Local follow-up validation passed 14 native Windows DPAPI/import/launcher cases,
including real encryption, owner-only ACLs, corruption/project rejection,
preserved import values, missing-value refusal, and environment restoration on
successful and failed startup. Compose import parsing is real; launcher success
uses synthetic command/HTTP stubs to avoid modifying the existing stack.
The seven existing engine-guard and nine migration-policy regressions also
passed. This follow-up does not change backend binaries, the model, or seed data;
the complete SQL/image evidence above remains scoped to the original commit.

Core OPS-C05 does not impose hosted Azure application deployment. Existing
local/tagged-image delivery remains the target; a hosted production vault or
deployment must not be invented as an additional acceptance criterion.
Protected Release publication and human ADR approval remain explicit review
gates, not changes the agent may self-approve.

Final ignored local TRX:
`artifacts/tests/_68b3e35604e8_2026-12-10_21_09_40_net10.0.trx` (261 tests).
This file is workstation evidence, not a durable Actions link.

The first local pass needed a command-only audit override because the inherited
cryptography dependency was vulnerable. After explicit engineer approval and
[exact-version vetting](../dependency-vetting.md#db-c04-security-pin),
`Microsoft.Bcl.Cryptography` is pinned to 10.0.16, the runtime image to 10.0.16,
and the SDK to 10.0.405. The updated image builds with ordinary auditing enabled,
and both expanded HTTPS scenarios passed twice on that image. No audit or
image-scan gate was weakened. The final SQL/scan results above supersede the
earlier override-based functional evidence; hosted CI remains a separate gate.

## Application identity and secrets

`buildingops_app` gets SELECT/INSERT/UPDATE/DELETE on application `dbo` objects,
with an explicit write denial on EF migration history. It gets no schema,
database-owner or server-administrator grant. Immutable-history triggers and
API authorization remain required; CRUD permission is not a lease exclusion
constraint. Provisioning verifies the configured password and rejects an
already overprivileged application identity without resetting it.

The API gets its password from `/run/secrets/application_password`, not an
`sa` connection string. Compose secret sources are environment/private `.env`
for local demos; Compose does **not** make a plaintext `.env` an encrypted
production vault. Keep that file private, and supply environment secrets from
the CI secret store or an approved workstation secret store. The SQL/migrator
credential is isolated from API/frontend containers. Hosted Azure SQL can retain
the existing password-free managed-identity profile. A production deployment
must use its approved external secret store (for example Key Vault) or managed
identity, not committed/local-demo passwords.

SQL connections require encryption. Local SQL's self-signed certificate still
uses `TrustServerCertificate=true`; production requires a trusted SQL certificate
and certificate validation. This change does not certify production DB-C09.
