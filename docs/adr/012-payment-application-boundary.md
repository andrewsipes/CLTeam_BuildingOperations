# ADR-012: simulated-payment application and adapter boundary

- Status: Proposed
- Date: 2026-12-28
- Author(s): Copilot-assisted draft; Ryan approved the implementation slice,
  not acceptance of this ADR.
- Work item and requirement IDs: [ARC-02 #204](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/204),
  preserving M5-09, BE-C06 and the structured-audit contract.

## Context

The existing controller-based modular monolith mixes payment orchestration,
domain decisions and SQL effects inside one action. Open BE-C01 PR #368
defines module boundaries separately. This slice must not edit its files,
change public contracts, introduce a payment network or rewrite all modules.
See the [scoped spec](../specs/arc-02-payment-boundaries.md).

## Decision

Keep the existing backend project and Billing module. Use a thin payment
action for MVC binding and response mapping; an application service for
orchestration; pure domain payment values/rules; and explicit authorization
and persistence ports implemented by adapters using the existing scoped
`Access`, EF context and `Changes`.

The persistence port exposes only this workflow's locked transaction:
retry lookup, balance read, payment/audit/outbox save, commit and disposal.
Do not expose `IQueryable`, EF transactions, HTTP context or a generic CRUD
repository to the application. Keep the existing provider interface and put
its fake implementation in the adapter folder. Composition remains in
`Program`; callers must not instantiate adapters in the application service.

```mermaid
flowchart LR
    HTTP["MVC payment action"] --> APP["Payment application service"]
    APP --> RULES["Pure payment values/rules"]
    APP --> PORTS["Authorization / transaction / provider ports"]
    SQL["SQL and scoped-access adapters"] -. implement .-> PORTS
    FAKE["Local fake provider adapter"] -. implement .-> PORTS
    SQL --> STORE["Existing SQL / audit / outbox"]
```

Ports are dependency seams, not new trust boundaries. Authorization still
uses the existing account/building/own-statement policies before validation
or writes. Keep locks, all SQL predicates, retry identity, provider-call
ordering, commit and cache invalidation unchanged. Separate failure auditing
still runs after an uncommitted transaction is disposed.

## Alternatives considered (with pros and cons)

- Retain controller orchestration: smallest diff, but leaves the requested
  application/adapter separation unimplemented.
- Split the entire backend into projects now: stronger compiler boundaries,
  but substantially larger migration risk and direct overlap with BE-C01.
- Add generic repositories or mediator packages: reusable machinery, but
  unnecessary indirection/dependencies for this bounded workflow.

## Consequences (positive, negative, risks)

Application tests can exercise sequencing and failures without HTTP/SQL.
The transaction port must preserve disposal on every return/exception,
including failed lock acquisition; real-SQL tests remain essential.
Single-assembly namespaces are logical boundaries, not compiler isolation.
Other controllers and mixed Shared concerns remain; ARC-02 is not complete.

The API/OpenAPI/client contract and SEC-01 controls remain unchanged.
No new personal data, credentials, network destination, persistence engine,
table, column, relationship, index, query shape, normalization/embedding or
pooling choice is introduced. Existing model/dictionary, index rationale
and historical execution plans remain valid, not newly measured evidence.
Update transaction ownership and the M5 implementation note with this slice.

## AI assistance (if any) and how the decision was verified

Material: an AI assistant using Copilot SDK in VS Code inspected current
contracts, SQL transaction code, existing tests and PR #368's exact guard.
It drafted this Proposed decision and implemented the bounded design.
The [verification record](../specs/arc-02-payment-boundaries.md#local-verification-2026-12-28)
contains the overlapping 43/43 and 26/26 focused SQL/application runs,
generator equality, formatting and ARC-08 results, including the corrected
fault injection and remaining metadata gaps. Ryan's scope approval does not
establish independent verification, ADR acceptance, hosted readiness or
issue closure. The pending BE-C01 compiled guard still needs integration
verification; it was inspected, not executed from this Preview checkout.
