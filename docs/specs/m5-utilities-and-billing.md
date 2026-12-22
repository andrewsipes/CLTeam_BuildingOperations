# Feature spec: M5 utilities, billing, and payments (retrospective)

- Requirements: [M5 (#13)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/13);
  baseline and implementation: [feature-spec index](README.md).
- Evidence: [billing API](../../backend/Modules/Billing/BillingController.cs),
  [calculation rules](../../backend/Modules/Billing/BillingCalculator.cs).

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
