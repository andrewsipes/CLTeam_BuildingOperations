# Feature spec: M5 utilities, billing, and payments (retrospective)

## PX-01 collection amendment (2026-12-29)

This supersedes the December 23 browser-aggregation implementation for the four
main tables. Statements, meters, tariffs and billing runs now fetch only the
selected server page, with backend search/filter/sort and filtered totals.
The [PX-01 endpoint table](px-01-server-list-queries.md#api-contract) defines
supported fields/defaults, exact-date/decimal searches and UTC inclusive bounds.
Dropdown choices use independently retryable scoped metadata, including
authorized historical statement units, instead of values from the current page.
Preserve named scroll regions, Clear/date feedback, loading/empty/error/populated
states, actions/dialogs and signed-credit/Overdue semantics. Reading history
explicitly retains its prior local filters. Full map/form choices and payment/
credit/preview/issuance rules are unchanged; no schema or dependency change.

## PR integration verification (2026-12-23)

The full post-Preview-integration SQL suite passes 538/538. Hosted CI exposed
shared browser-fixture interference: both the M5 workflow and Scenario B issued
the one unissued Aurora month. CI now runs the ordinary scenarios first, then
recreates only its disposable Compose fixture and runs M5 separately. No retained
or deployed application database is reset, no billing conflict is bypassed, and the scenario
runner's exact-file exclusion has a regression check. The unit-history browser
test selects its named water meter rather than assuming the unit has one meter.
All browser workflows remain required; none is silently skipped.
Production-image Edge verification passes for the complete M5 workflow, the
unit-history workflow with both the seeded and newly added meters present, and
Scenario B's monthly issuance/payment/notification workflow on a fresh fixture.

### Fresh-fixture month-boundary correction (2027-01-01)

The dedicated M5 CI step seeds with `DEMO_REFERENCE_DATE` set to UTC today
minus two days, after verifying its exact disposable project name. The browser
requires that same canonical `yyyy-MM-dd` reference and derives billing month
boundaries from it; it still records new readings on actual today/yesterday.
This preserves a real calendar-month issuance while keeping its closing
boundary strictly before yesterday, including the first two days of a month.
Using the current month on January 1 had correctly triggered `409` for a
reading inside an issued period. Runtime protection and seed implementation
are unchanged; the ordinary scenarios retain their previous fixture reference.

The corrected scenario passed **1/1** locally against newly built production
frontend/API images and fresh synthetic SQL, using
`npm --prefix frontend run test:e2e -- billing-prerequisites.spec.ts --output ../artifacts/playwright/px03-date-verification`.
The owned fixture and verification image tags were cleaned afterward.
See [PX-03's dated CI correction](px-03-consistent-validation.md#month-boundary-ci-fixture-correction-2027-01-01-local-evidence)
for exact checks, checked target revisions and unresolved audit/secret-scan gates.
This is local evidence, not a complete new-head CI or hosted acceptance result.

## Billing navigation feedback (2026-12-23)

The statement list orders its columns as Unit, Issue date (UTC), Adjusted
statement total, Outstanding balance, Status and Details. Issue date is the
original statement/run issuance date, not the billing period or due date.
Outstanding uses authoritative adjusted charges minus recorded payments and
labels negative credit balances. All date-bearing collections support optional
inclusive From/To filters alongside their existing search/facets: statement/run
issuance (UTC), meter installation, tariff effective and reading dates.
Reversed ranges show an error, Clear resets bounds, and unknown legacy dates
match only when date bounds are empty. No filtered subset is represented as the
full authorized dataset; pagination and scope-reset rules remain in force.

The engineer explicitly limited this redesign to Billing & utilities. Its top
toolbar exposes Update payment terms and Issue billing period to the building
manager, along with Review preview, confirmed issuance, Add meter and Add tariff.
Read-only roles retain their existing viewing rights, not manager actions.
Statement detail and meter-edit/create forms open as dialogs rather than
pushing other sections down the page.

Generating a preview opens a searchable popup containing every unit's total,
resolved due date and expandable charge details. Minimize retains the preview;
the toolbar can reopen or issue it. Issuance from either location uses the same
confirmation and preview fingerprints. Edited inputs or saved configuration/
readings invalidate the preview; building changes clear all scoped drafts.
No new persisted approval or preview entity is introduced.

Each records section (statements, meters, tariffs, billing runs, reading history)
has its own bounded scroll area, search, applicable filters, counts and pagination.
Search covers the complete authorized dataset retrieved through existing paged
API reads, not only the current screenful. Later-page failures remain explicit.
Separate reading View/Record actions and photo authorization remain unchanged.
API/schema/data-model contracts are unaffected; see the billing navigation
amendment in the rendering strategy and Proposed ADR 006.

- Requirements: [M5 (#13)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/13);
  baseline and implementation: [feature-spec index](README.md).
- Evidence: [billing API](../../backend/Modules/Billing/BillingController.cs),
  [calculation rules](../../backend/Modules/Billing/BillingCalculator.cs).

## Selected prerequisite work (2026-12-22; implementation contract)

### M5-02 validation feedback (2026-12-23)

Extend the selected M5-02 work only: optional resident/manager reading photos and
a named, keyboard-accessible reading-history modal instead of an inline section.
Checked Main `ff238f44d617d909114a0ce756c59c028f24e952` and Preview
`4387f3782a04c9d85108df7ab8f90b3cac0252c6`; project #48 remains In progress.
SEC-07 #137 is Todo with no assignee or overlapping upload PR found. Apply its
relevant content/size/private-download controls to this new flow without claiming
to finish SEC-07 or the rest of M5.

The existing JSON reading request gains optional base64 `photo`, stored atomically
with its reading. Existing no-photo submissions remain valid. Accept PNG/JPEG
signatures with expected container boundaries, not filenames or client MIME.
Reject empty, oversized, malformed-base64, unsupported and truncated input;
decoded bytes must not exceed 2 MiB. Requests above 2,900,000 bytes return
correlated 413 `payload_too_large`, without persisting a reading or echoing
submitted data. Photos are immutable private SQL bytes, not
public links. An authorized meter-scoped download returns an attachment with a
generated reading-ID filename, `no-store` and `nosniff`. Lists expose only nullable
`photoContentType`, never bytes. Unknown historical readings have no photo.
Keep resident own-unit authorization, manager writes, administrator read-only,
period uniqueness, audit redaction, and concurrent scope revalidation unchanged.

The engineer's further 2026-12-23 feedback requires separate **View** and
**Record** row actions for every permitted writer, including residents and
building managers. View is history/download-only; Record is entry/photo-only,
with no history fetch. Read-only roles retain View without Record. Shared modal
shell code does not combine the two workflows. API contracts, permissions and
the data model remain unchanged by this UI separation.

Each modal identifies the meter, preserves its applicable history view states
or optional-photo submission, and traps focus using native `dialog`
plus explicit Tab/Shift+Tab boundary wrapping,
closes with Close/Escape and restores the opener. Pending submissions prevent
close; switching building or reopening another meter discards the old draft.
Do not reset retained demo data or invent historical photo evidence.

The engineer selected M5-01 (#47), M5-02 (#48), M5-06 (#52) and M5-09
(#55) in full, not the entire M5 epic. This section describes the intended
changes before implementation; it is not passing-test or deployment evidence.
The branch starts at Preview `3f5b8c7eb0c673d9e1300448ad39e7556d096342`;
Main was checked at `ff238f44d617d909114a0ce756c59c028f24e952`.
Existing scoped access, append-only financial history, exact decimal allocation,
preview fingerprints and idempotent issuance/payments must be preserved.

### M5-01 meter details

New meter creation requires an explicit installation date and unit of measure
(bounded, nonblank text, for example `m3` or `kWh`). Existing meters retain null
metadata until a manager supplies the actual values; no dates are invented.
Updates may omit both new fields for older clients, preserving existing values,
but cannot supply only one. Installation cannot be future dated, later than
retirement or later than an existing reading. A measurement unit cannot change
after readings exist. Readings before a known installation date are rejected.
Cold water, hot water and heating are enabled catalog choices alongside the
existing water, electricity and gas entries. Creation and reassignment must use
an active unit in the same building; existing authorization remains server-side.

This intentionally strengthens the create request: older callers must supply
`installedOn` and `unitOfMeasure`. Update Version and retirement semantics remain.
History reads expose unknown legacy details as null, not as asserted facts.
The engineer confirmed the required API contract on 2026-12-22 and directed
updating affected project callers rather than adding a legacy-create path.
Compatibility diagnostics must remain visible as an explicitly reviewed
transition; the baseline is not reset.

### M5-02 one reading per explicit period

Each new reading identifies its period with `periodFrom` and `periodUntil`.
The closing reading date must be after the start and on/before the end,
within a positive period of at most 366 days. Adjacent periods may share a
boundary; overlapping periods cannot each accept a reading for the same meter.
Existing date uniqueness, non-decreasing values and immutable issued boundaries
remain. Baseline/boundary readings use their own preceding period, not a second
reading assigned to the period they open. Split periods remain supported.
Historical rows retain unknown period metadata; an existing dated reading
inside a new closing-period window prevents a duplicate. No period is invented
for retained history. Residents remain restricted to their current unit's
meters; managers may submit unit or common-meter readings. The initial
2026-12-22 scope added no photo-upload capability; the 2026-12-23 feedback
amendment above supersedes that boundary with optional photos.

### M5-06 due dates and reasoned adjustments

The building stores nonnegative payment-due days, default 30. A manager may
change that setting with rowversion concurrency. Omitting a due date uses the
UTC issue date plus those days; an explicit due date remains supported. Preview
shows the resolved date and includes it in the fingerprint. A retry of an
already issued run uses its retained due date, not today's configuration.

Preview remains read-only and approval/issue remains one confirmed action.
Optional named expenses are inputs to this run, not a new expense-management
catalog; each receives its own exactly allocated statement line. The legacy
shared-cost input remains a separate expense. An issued run retains an input
fingerprint so retries cannot replace its expense inputs.

Corrections append signed two-decimal adjustments with a reason, actor, time
and retry key; issued lines and original statement totals are not overwritten.
Adjusted charges cannot become negative. A credit after payment may produce
a negative outstanding balance, explicitly a credit owed, not an executed
refund. Payments, detail/list/unit/dashboard balances, overdue work and the
SQL reconciliation view must all include adjustments. No refund/provider
transaction is authorized or simulated by an adjustment.

The refreshed Preview is `4387f3782a04c9d85108df7ab8f90b3cac0252c6`;
Main remains `ff238f44d617d909114a0ce756c59c028f24e952`. PR #369 merged while
this branch was in progress. Its reconciliation migration and tests are reused
as the dependency baseline, then extended by a later additive migration.
The integrated migration remains byte-for-byte unchanged; its imported tests
are adapted to exercise their historical schema baseline before later upgrades.

### M5-09 simulated payment records

Managers supply amount, payment date, method (nonblank text up to 30 characters)
and reference (nonblank text up to 120 characters), plus the existing retry key.
Payment dates cannot be future dated. Residents supply only amount and retry key;
an injected fake provider supplies the UTC date, `Simulation` method and a stable
simulation reference. No card/bank credentials, network provider or actual money
movement is involved. A manager/resident dual role uses the manager contract.

Exact retries preserve the original payment date and recording timestamp.
Manager retry identity includes all normalized metadata, not just amount.
Partial payments remain supported; statement locking serializes payments with
credits and prevents overpayment. The retry key already satisfies the issue's
idempotency alternative; reference is descriptive, not a second unique key.
Existing rows retain null date/method/reference, displayed as unknown historical
metadata rather than inferred from the recording timestamp. Scoped statement
detail includes payment history; references are redacted from application audit.

**ARC-02 implementation separation (2026-12-28):** the payment HTTP action
retains its MVC request/response contract and audit annotation; orchestration
and pure rules move behind [payment application/adapter boundaries](arc-02-payment-boundaries.md).
The SQL adapter reuses the same scope checks, queries, lock order, financial
save, success audit/outbox and commit helper. The local fake provider remains
substitutable through its existing interface. This refactor adds no HTTP,
financial, storage or real-provider behavior; broader ARC-02 remains open.

### Local validation update (2026-12-23; supersedes historical gaps below)

The four selected prerequisite implementations are present on the uncommitted
topic branch. New requests require meter metadata and explicit reading periods;
manager payment metadata is conditionally required at runtime, while the
resident path deliberately omits it. Building payment settings, named per-run
expenses, append-only reasoned adjustments and scoped payment history are
implemented. Midperiod installation/retirement/tariff changes require split
billing; meters installed on/after a period's end do not require earlier reads.
Legacy metadata remains explicitly unknown.

The full isolated SQL run executed 530 tests: 528 passed and two historical-schema
fixture tests failed because their setup used current payment metadata against
an older schema. The fixtures now insert only columns available at that historical
baseline. The follow-up migration/reconciliation run passed 34/34, including both
previous failures; a separate feature-method run passed 19/19. This is not a claim
that a second complete 530-test run was performed. Reproduce the focused runs with:

```powershell
.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~ProgrammableDataObjectTests|FullyQualifiedName~MigrationSeedTests'
.\scripts\Test-Backend.ps1 -KeepResults -Filter 'FullyQualifiedName~BillingTerms|FullyQualifiedName~BillingNamedExpenses|FullyQualifiedName~BillingAdjustments|FullyQualifiedName~BillingCredits|FullyQualifiedName~ReadingPeriods|FullyQualifiedName~Simulated|FullyQualifiedName~AdministratorPayment'
```

Also passed: 301 frontend tests; 11 front-door tests; frontend lint, formatting,
TypeScript, generated-client check and production build; changed-source C#
formatting; and 42 API-checker tests. The refreshed Preview compatibility report
covers 134 operations, retains 35 existing success-schema gaps and explicitly
records 18 exact reviewed contract diagnostics. Migration policy passes against
Preview using an isolated index for the unchanged imported dependency; the real
staging area is untouched.

The real-browser workflow in
[`billing-prerequisites.spec.ts`](../../frontend/e2e/billing-prerequisites.spec.ts)
passed 1/1 against the production frontend, API and isolated SQL Server using
installed Microsoft Edge. Six focused screenshots cover named-expense preview,
manager receipt and credit, meter metadata, explicit reading period, resident
fake-provider receipt and administrator read-only controls. API reads assert
the persisted values rather than treating screenshots alone as proof. To run
the tracked test, provide `SIGNATURE_BASE_URL` for a disposable HTTP localhost
fixture, its `DEMO_PASSWORD` and the exact `DEMO_REFERENCE_DATE` used to seed
it (canonical `yyyy-MM-dd`), then run
`npm exec playwright test e2e/billing-prerequisites.spec.ts` from `frontend`
with the project's declared browser installed (or an explicit installed-Edge
configuration). The test intentionally changes the disposable fixture, not a
shared or hosted environment. Local harness CORS includes its exact public
origin; application authentication and CSRF protection were not weakened.
These are local results, not merged-branch or deployed acceptance evidence.

The available Windows shell has Node 26.13.0, not the documented Node 24.23.0.
Its experimental Web Storage exposure caused unrelated jsdom dashboard setup
failures; the complete frontend checks above passed with
`NODE_OPTIONS=--no-experimental-webstorage`. Project pins/dependencies were not
changed. This is additional local evidence, not a claim of Node-24 validation
or deployment. Historical sections below describe their dated earlier state;
their date-only/no-reference claims do not describe the selected amendment.

## BE-C08 reliability update (2026-12-22)

[BE-C08](be-c08-scheduled-jobs.md) reuses the payment statement-row guard
before marking a candidate overdue, then rechecks its unpaid balance.
Full payment committed before that guard prevents a false overdue notice;
partial payment can still leave an overdue balance. The UTC date must be
strictly after the immutable due date. `Overdue` remains a historical
processing marker and does not clear on later payment. Payment routes,
validation/replay rules, immutable financial content and SQL schema remain
unchanged. Committed-run logs contain counts, not billing content.

## Problem and scope

Building managers need to turn readings, leases, and shared expenses into
traceable statements. Residents need scoped access to their own readings
and statements. Payments represent simulated entries, not a payment provider.

## Acceptance criteria and current evidence

- **M5-01–04:** Scoped managers manage meters and tariffs. Residents can
  read or submit readings for eligible meters for their own unit, not shared
  meters. Duplicate dates, future dates and invalid decreases are checked.
  Preview supports retirement with a final reading and retains history.
  Tariffs have effective dates; the implemented reading constraint is by
  date, not proof of one reading per configured billing period.
- **M5-05–08:** Billing previews are read-only; issuance rejects a stale
  preview and writes immutable statement content atomically. Rent uses
  calendar-day proration; shared expenses allocate equally or by area.
  Decimal rounding preserves the total using stable remainder allocation.
  The API exposes preview and issuance rather than a separate approval
  operation. Paid amounts and overdue state do not rewrite issued lines.
- **M5-09–12:** Simulated payment retries use an idempotency key; conflicting
  reuse and overpayment are rejected. Statement detail exposes balances,
  charge lines and payments within role scope. The full consumption chart,
  payment-reference workflow, missing-reading reminders, and late fees
  are not credited here.

## API contract

Under `/api/v1`, `/meters`, `/meters/{id}/readings`, and `/tariffs`
handle inputs. `POST /billing-runs/preview` accepts building, period,
due date, and allocation inputs. `POST /billing-runs` issues against
the current preview. `/statements` exposes scoped history, and
`POST /statements/{id}/simulated-payments` takes amount and idempotency key.
See [OpenAPI](../openapi/v1.json).

**2026-12-08, BE-C05:** A future retirement date returns `422`
(`future_retirement`), like a future reading. Conflicts with recorded readings
or issued billing periods still return `409`. Rejected retirement requests
do not change the meter or record an update audit event.

## Data changes

SQL Server stores meters, dated readings, effective tariffs, billing runs,
statements, lines, and simulated payments. The
[meter-retirement migration](../../backend/Migrations/20261202233726_MeterRetirement.cs)
adds retirement data without deleting readings. This spec adds no migration.

## Test cases

[DomainTests](../../backend.Tests/DomainTests.cs) cover proration and exact
remainder allocation. [ApiTests](../../backend.Tests/ApiTests.cs) exercise
stale-preview rejection, retry/concurrency and immutable issued records.
[LifecycleTests](../../backend.Tests/LifecycleTests.cs) cover meter retirement
and [PermissionTests](../../backend.Tests/PermissionTests.cs) cover resident
and administrator boundaries. These are not a deployed Release billing
scenario or a claim that all M5 requirements passed.
