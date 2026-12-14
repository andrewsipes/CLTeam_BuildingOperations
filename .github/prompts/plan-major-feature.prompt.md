---
description: Plan a major Building Operations feature before implementation.
---

Plan the requested work item before editing application code.
Follow the [repository instructions](../../AGENTS.md) and use the
[feature-spec template](../../docs/specs/feature-spec-template.md).

Read the actual issue and acceptance criteria. Compare the feature on fresh
`origin/preview` and `origin/main`, including relevant open or merged PRs.
Give the checked revisions and links to the existing code, contracts, and
tests. State what to reuse or extend, what must not change, and what still
needs a decision. If you cannot inspect an essential source, name the gap.

Return a concise spec with a work-item link, observable acceptance criteria,
API and data impact, and tests tied to those criteria. Separate intended
changes from behavior already implemented. Do not invent approvals, start
implementation, or mark the work item complete.

Include an architecture-impact assessment identifying the feature specs,
architecture documents and ADRs that implementation must update in the same
change. Review the M1-M7 data model and dictionary; identify affected entities,
relationships, constraints, access patterns and normalization/embedding
decisions, or explain why they remain accurate. Follow
[Specs and architecture](../../AGENTS.md#specs-and-architecture); planning a
decision does not change an ADR's approval status.
