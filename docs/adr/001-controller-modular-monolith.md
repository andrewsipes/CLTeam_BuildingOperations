# ADR-001: Controller API in a modular monolith

- Status: Proposed
- Date: 2026-12-22
- Author(s): GitHub Copilot CLI (AI-assisted draft; maintainer review pending)
- Work item and requirement IDs: [BE-C01 #97](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/97); preserves ARC-01 and BE-C02 through BE-C08

## Context

The existing [ASP.NET Core host](../../backend/Program.cs) and
[project](../../backend/backend.csproj) use .NET 10, MVC controllers, EF Core
and one SQL database. The Next.js frontend is a separate presentation host
calling this API, not a second business-rule or SQL implementation.
This ADR documents the existing choice; it does not claim a new architecture,
a framework upgrade or prior human acceptance.

The [BE-C01 boundary and verification note](../architecture/api-module-boundaries.md)
records the inspected Preview/Main revisions, module ownership, permitted
cross-module contracts and the distinction between logical and security boundaries.

## Decision

Retain ASP.NET Core on **.NET 10**, the required LTS line. Retain
attribute-routed **controllers for business HTTP endpoints** and one modular
backend deployment. Use the existing `AddControllers` / `MapControllers`
composition and shared validation, safe errors, authentication/authorization,
OpenAPI and transaction infrastructure.

Controller grouping makes related actions and request/response metadata
discoverable together. Existing MVC binding/DataAnnotations validation,
`ApiController` behavior, authorization attributes and generated contracts
already support the application's multi-action workflows. Rewriting them
would add compatibility risk without a requirement benefit.

The small `/health/live` Minimal API and mapped readiness/OpenAPI endpoints
are infrastructure exceptions, not an alternative business API style.
Initialization commands and the in-host worker remain composition/operations
concerns, not HTTP module controllers.

Use the existing namespaces under `backend/Modules`: Identity, Properties,
Occupancy, Maintenance, Billing, Communications, plus the cross-domain
Dashboards projection module. Shared EF entities/context, authorization,
audit/outbox/cache and worker orchestration remain explicit shared services.
These are **seven** logical code modules: M1-M7 is a responsibility mapping,
not a claim that every requirement family has its own assembly or database.
Only the documented cross-module helpers and DTOs may be imported; controllers
must not be called or injected by another controller/module.

## Alternatives considered (with pros and cons)

- **Rewrite business endpoints as Minimal APIs:** viable ASP.NET Core style
  with concise small handlers, but would relocate established binding,
  authorization, metadata and transaction logic. Not selected for an existing
  controller API with no requirement for that migration.
- **Separate assemblies/DbContexts per module:** stronger compile-time
  isolation, at the cost of a coordinated entity/transaction/migration
  refactor. Not necessary to establish the current logical module ownership.
  ARC-02's wider layer/adapter requirement remains separate, not waived or
  declared complete here.
- **Microservices:** allow independent deployment/scaling but introduce
  distributed authorization, consistency, delivery and operational concerns.
  The current shared transaction workflows do not justify that split.
- **An undifferentiated controller/shared folder:** minimal enforcement
  overhead, but obscures ownership and makes accidental controller coupling
  easy. Retain module folders and add executable dependency checks instead.

## Consequences (positive, negative, risks)

No existing URI, JSON schema, status, permission, error, health path or
initialization behavior changes. Existing transactions, SQL locks, cache
invalidation and scheduled-job commit/outcome semantics are preserved.
No new dependency, service, network hop or .NET 11 adoption is introduced.

The shared assembly and EF model deliberately permit authorized cross-domain
queries/transactions. They are not hard isolation. The dependency tests cover
declared types and compiled IL references, including generated async/lambda
code, not reflection/dynamic loading, SQL text or malicious code. Runtime
authorization and SQL controls remain mandatory.

Reviewed [data model](../architecture/data-model.md),
[dictionary](../architecture/data-dictionary.md),
[transaction/pooling note](../architecture/sql-transactions-and-pooling.md),
[API conventions](../architecture/api-conventions.md) and
[threat model](../architecture/threat-model.md). Entity ownership descriptions
remain valid. No schema, ERD, column, index, access-path, migration,
normalization/embedding or transaction boundary changes are made.

## AI assistance (if any) and how the decision was verified

**Material:** GitHub Copilot CLI inspected source, requirements and existing
tests; drafted this ADR/boundary note and dependency regression checks.
Validation results are recorded in the boundary note. No framework package
was added. Existing framework APIs are used by the tests.

This is a proposed, retrospective architectural record plus new enforcement,
not a versioned pre-implementation feature spec or proof of participant
authorship for ARC-07. Human review/acceptance remains required.
