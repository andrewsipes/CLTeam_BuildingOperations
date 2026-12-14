# Spec: <feature>

Copy this template to `docs/specs/<feature>.md`. Write and version the spec
before starting AI-assisted implementation of a major feature, then link it
from the implementation PR. Keep it short. If an API or data change is not
needed, say so and record any existing contracts that must be preserved.
See the [FE-C01 spec](./fe-c01-frontend-foundation.md) for a worked example.

- Spec author(s):
- Work item and requirement IDs:
- Implementation PR(s) and verification evidence (add as available):

## Problem and users

<!-- Who is affected, what problem are we solving, and what is out of scope? -->

## Existing behavior and integration plan

<!-- Follow ../../AGENTS.md. Record checked preview and main revisions and link relevant work items, PRs, code, contracts, and tests. Explain what to reuse or extend, what must remain compatible, and any overlap to resolve before implementation. If documenting work after implementation started, label it retrospective. -->

## Acceptance criteria (Given / When / Then)

<!-- Tie each observable outcome to a requirement ID and write it as Given / When / Then. -->

- Given <initial state>, when <action>, then <observable result> (requirement <ID>).

## API contract (endpoints, payloads, errors)

<!-- Describe affected endpoints, request/response shapes, authorization, errors, and compatibility. Link the contract if available. -->

## Data changes (entities, migrations, indexes)

<!-- List affected entities, constraints, indexes, migrations, and stored-data changes, or state None. Describe backfill, compatibility, and rollback where applicable. Update affected architecture/model/dictionary documents with the implementation. -->

## Edge cases and failure modes

<!-- Address applicable invalid/boundary inputs, authorization denials, empty/missing data, retries/duplicates, concurrency, stale updates, dependency failures, and recovery. State exclusions and unresolved risks instead of assuming success. -->

## Test plan

<!-- Map cases to acceptance criteria. Include failure and regression cases where relevant, and state what needs real-browser, integration, or deployment evidence. -->

## Open questions

<!-- Record unresolved decisions and dependencies. Flag anything blocking implementation. -->
