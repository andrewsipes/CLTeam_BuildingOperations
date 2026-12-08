---
description: Review a Building Operations PR for overlapping work and regressions.
---

Follow the [repository instructions](../../AGENTS.md). Read the PR,
its linked work item and any required spec. Compare its diff with both
fresh `origin/preview` and `origin/main`, relevant open or merged PRs,
and the actual code and tests. Report whether the changes extend the
existing path, duplicate it, overwrite behavior, or diverge from the
verified contract. A clean merge is not evidence of behavioral compatibility.

Return the compared revisions and concrete evidence links. List actionable
findings first, with a file or symbol, the affected behavior, and the
missing or contradicted evidence. Separate merge conflicts from behavioral
conflicts and missing verification. If there are no findings, report what
you checked and what remains unverified. Do not approve, edit, merge, or
close anything as part of this review.
