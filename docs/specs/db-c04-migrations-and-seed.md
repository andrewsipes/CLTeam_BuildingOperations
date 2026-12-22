# Spec: DB-C04 migrations and reproducible seed

- Spec author: engineering with material GitHub Copilot assistance.
- Work items: DB-C04 #111; direct dependency PX-08 #198; integration with
  DB-C01-C03, DB-C09 and OPS-C03-C05.
- Status: Retrospective for this local implementation; not a pre-implementation
  spec, acceptance approval, PR, or remote pipeline claim.
- Implementation and evidence: [runbook](../architecture/migrations-and-seed.md).

## Problem and users

Contributors need reviewed, repeatable schema evolution. Demo users and the
jury need synthetic scale and the named personas to replay both signature
scenarios without manual data construction.

## Existing behavior and integration plan

Checked `origin/preview` at `cd887156ce43a368d1c16259c8f7db398028b061`
and `origin/main` at `aab77de6d2835ee912275f60838b47f1be38e484`.
The project board was read with the authorized owner account: DB-C01-C03 are
Done; DB-C04, DB-C09 and PX-08 are Todo; OPS-C04-C05 are In progress.
See the [local transport follow-up](ops-c04-deployment-and-bootstrap.md#certificate-free-local-login-2026-12-11)
for how the disposable verification stack authenticates without certificates.

Reuse SQL Server/EF migrations (DB-C01), the existing M1-M7 model (DB-C02),
DB-C03's composite FKs/checks and lease unit-lock protocol, M4/M5 endpoints,
local-cookie/CSRF authentication, and OPS-C05's disposable image smoke harness.
Keep the small API regression fixture and existing role/dashboard fixtures
unchanged. No frontend or endpoint contracts change.

## Acceptance criteria (Given / When / Then)

- Given empty disposable SQL, when CI runs migrations and demo seed, then the
  complete chain applies and PX-08/Aurora/persona assertions pass (DB-C04/PX-08).
- Given fixed reference date and random seed, when separate databases seed,
  then logical data matches, excluding salted hashes and SQL rowversions.
- Given prior fixture progress, when seed repeats, then rows/passwords are not
  reset; conflicting explicit seed settings fail instead of silently changing it.
- Given the previous released schema and existing data, when upgraded, then
  existing data remains and no demo data is inserted.
- Given an invalid migration or edited/deleted/renamed integrated migration,
  when checked, then CI fails.
- Given source or matching tagged Release images, when one-command startup is
  requested with seed, then a controlled migration finishes before the limited
  API principal starts and the demo can replay both scenarios.
- Given the disposable localhost stack, when the end-to-end runner uses the four
  real local accounts, then repair/photo/map/notification and billing/payment
  workflows pass, including safe repeated execution.

## API contract (endpoints, payloads, errors)

No route, JSON schema, role rule, domain status, or OpenAPI change. The new
operator-facing `--seed` content requires explicit demo credentials and
Development/Local, including when using Release-built images.

## Data changes (entities, migrations, indexes)

No model/column/key/index migration. All fixture data is created outside
migrations in one transaction. See the runbook for reserved IDs, account roles,
minimums, historical periods, repeat rules and controlled initialization.
The [model](../architecture/data-model.md) and
[dictionary](../architecture/data-dictionary.md) remain structurally accurate.
The [proposed ADR](../adr/009-controlled-database-initialization.md) covers the
initializer/runtime identity split and updates the deployment architecture.

## Edge cases and failure modes

Reject unsafe seeding modes, missing/short passwords, reserved identity/building
collisions, malformed reference dates and changed explicit seed settings.
Migration/provisioning errors block startup. Do not rotate passwords by editing
fixture configuration or automatically fix invalid existing data. The seed
never deletes real rows. Historical financial data remains immutable.

## Test plan

`MigrationSeedTests` verifies clean install/model alignment, previous-release
upgrade retention of linked lease/financial data without demo insertion,
per-meter monthly reading continuity, per-unit statement coverage, required
volumes/fixtures, repeat preservation, determinism, unsafe-mode denial and application SQL permissions. Existing
integrity/lease tests retain representative concurrency proof.
`Test-SignatureScenarios.ps1` invokes the FE-C11 Playwright suite, which
exercises real cookie sessions through the website proxy.
`Test-PublishedImages.ps1` runs the same suite on the delivery image pair.
The billing workflow replays the exact issuance and payment inputs and
checks idempotency within the browser run. Existing CI audit, image-scan
and frontend gates are retained.

**2026-12-21 release regression:** exercise both the v0.1.0
`MeterRetirement` and v0.2.0 `BuildingStatusOptions` baselines, plus the
previous release selected by CI through `MIGRATION_BASELINE`. Upgrade forward
from each baseline without downgrading an already classified schema.
The older baseline must still fail on unclassified retained building statuses
before the test explicitly classifies its synthetic sentinel as Inactive.
The v0.2.0 sentinel retains its original Active status. Both paths preserve
the same inventory, household, lease and financial identities/values and
insert no demo data. No migration, SQL constraint, runtime seed, data-model,
dictionary or ADR decision changes.

The approved cryptography/runtime patch restores normal audited builds rather
than weakening a gate; its exact-version vetting is recorded in
[dependency vetting](../dependency-vetting.md#db-c04-security-pin).

## Open questions

The session is local/uncommitted at the engineer's request, so there is no new
Actions run, PR, branch-protection change, or deployed Release evidence.
Human approval and those evidence links remain acceptance gates.
