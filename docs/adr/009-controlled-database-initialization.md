# ADR-009: separate controlled initialization from API database access

- Status: Proposed
- Date: 2026-12-10
- Authors: engineering with GitHub Copilot assistance
- Requirements: DB-C04 #111, PX-08 #198, DB-C09 #115, OPS-C04-C05

## Context

The existing API starts with `--migrate` using SQL `sa`. Its operator seed
contains only six units and no named persona accounts. The versioned schema,
SQL integrity rules, cookie authentication, and tagged-image smoke harness
already exist. See [ADR 002](002-database-engine-and-hosting.md) and the
[DB-C04 spec](../specs/db-c04-migrations-and-seed.md).

## Decision

Use a one-shot `migrate` Compose service built from the same API image.
Require successful migration and application-login provisioning before API
startup. The API uses a CRUD-only login and a mounted secret, never the migration
credential. Keep the existing managed-identity connection profile for Azure SQL.
Run full synthetic seeding only on explicit request, outside migrations.

Use stable reserved fixture IDs, a fixed configurable random seed and a
configurable reference date. Commit the dataset and its audit marker atomically.
Repeats preserve workflow state and passwords rather than resetting demos.

## Alternatives considered (with pros and cons)

- Keep API-owned `sa` migrations: less startup wiring, but the long-running API
  retains unnecessary privileges and delivery cannot distinguish initialization.
- Add DbUp/a second schema tool: supports SQL scripts, but duplicates the
  existing EF migration history and adds an unnecessary external dependency.
- Seed inside EF migrations: automatic but inserts demo data during real schema
  upgrades and couples credentials/business fixtures to permanent schema history.
- Automatically reset every seed run: easy replay but destroys retained demo
  progress and risks unrelated data; not selected.

## Consequences (positive, negative, risks)

Fresh installs/upgrades are tested separately, and migrations can fail before
the API serves traffic. Runtime credentials cannot run DDL or edit migration
history. App passwords need a separate private setting and explicit rotation;
provisioning does not silently reset an existing login.

Compose environment-backed secret mounts are a local/demo mechanism, not a
production vault. Local self-signed SQL certificates still need the
existing trust exception. See the [runbook](../architecture/migrations-and-seed.md)
for production boundaries and migration recovery review.

No ERD, column, index, FK, constraint, lease-writer, API or financial-calculation
change. The model and dictionary remain accurate; synthetic financial snapshots
use the existing stored totals/lines. Reverting initialization wiring requires
an explicit credential/deployment plan; do not downgrade a live schema or delete
seed data as a rollback technique.

## AI assistance (if any) and how the decision was verified

Material: GitHub Copilot inspected target branches and board, authored fixtures,
tests, startup integration and documentation, and executed local SQL/HTTPS
validation. An approved direct cryptography package pin is documented in
[dependency vetting](../dependency-vetting.md); the DPAPI follow-up uses existing
Windows/.NET APIs without another package. Human review is pending;
this ADR remains Proposed. Current evidence and limitations are recorded in
the runbook and local test artifacts.

## Follow-up: encrypted local source (2026-12-10)

The engineer approved Windows CurrentUser DPAPI storage for the four local
passwords. The launcher decrypts only within a bounded operation, restores
the caller environment even after failure, and fails closed for an explicitly
required or unreadable store. A verified import can remove plaintext password
assignments from `.env` without changing retained SQL credentials. Store files
are project-bound, outside Git, owner-ACL restricted, and never overwritten.
This changes credential sourcing, not the schema, database identity grants,
runtime secret mounts, hosting requirements, or Release approval rules.
The [secret runbook](../operations/secrets-and-identity.md) covers setup and
profile-loss/recovery limits. Native Windows regression tests gate backend CI;
human acceptance of this ADR is still required.
