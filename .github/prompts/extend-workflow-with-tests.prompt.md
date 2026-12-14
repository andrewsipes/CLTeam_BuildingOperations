---
description: Extend an existing Building Operations workflow with regression tests.
---

Follow the [repository instructions](../../AGENTS.md) for the requested work
item. Inspect the workflow on fresh `origin/preview` and `origin/main` and
check related issues, PRs, and tests. Identify the existing extension point
and the smallest change that meets the acceptance criteria. Preserve current
contracts, authorization boundaries, and user behavior unless the work item
explicitly changes them.

Reuse the existing implementation and test setup. Add focused coverage for
the new behavior and any regression the change could introduce. When
practical, show that the new regression test fails without the fix.
Run the smallest appropriate validation and report its results separately
from checks not run. If the change is a major feature and its prior linked
spec is missing, flag that before coding.

Assess architecture impact before editing. Update affected feature specs,
architecture documents and ADRs alongside the implementation, following
[Specs and architecture](../../AGENTS.md#specs-and-architecture). Review the
M1-M7 data model and dictionary for changes to entities, access patterns,
constraints or normalization/embedding decisions; update them when affected,
or explain why they remain accurate.

Report the checked revisions, evidence links, what was reused, and any
overlap or outstanding verification. Do not close issues or merge a PR.
