# Contributor templates

These templates align with Appendix D.1-D.4 of the supplied capstone
requirements screenshot. They retain the repository's integration,
architecture-review, verification, and issue-closure safeguards.

| Appendix | Template | How to use |
|---|---|---|
| D.1 | [Pull request](../../.github/pull_request_template.md) | Fill in the normal PR body and remove unused type choices. |
| D.2 | [Weekly release PR](../../.github/PULL_REQUEST_TEMPLATE/weekly_release.md) | Copy into the body of a `preview`-to-`main` PR; fill in version, week, captain, evidence, and rollback. |
| D.3 | [Architecture decision](../adr/adr-template.md) | Copy to `docs/adr/NNN-short-title.md` and obtain approval before changing Proposed to Accepted. |
| D.4 | [Feature spec](../specs/feature-spec-template.md) | Copy to `docs/specs/<feature>.md` and version before major AI-assisted implementation. |

For OPS-C08, use the [release checklist and local notes generator](../releases/README.md)
and [per-version record template](../releases/release-record.template.md)
alongside the weekly PR template. The [v0.1.0 sample](../releases/v0.1.0.md)
preserves its pending image-publication evidence rather than claiming rollout.

Use the [repository instructions](../../AGENTS.md) alongside these templates.
Their presence does not establish that a feature, release, or decision is
complete. Existing ADRs and historical specs are not retroactively rewritten
or marked accepted by adding these templates.

## Task assignment, links, and hours

Identify directly relevant tasks in the
[project backlog](https://github.com/users/andrewsipes/projects/5/views/1),
assign them to the contributing engineer without removing existing assignees,
and list their requirement IDs and links in the PR.

Record time in each linked task's **Hours Logged** field, not on the PR's
project item. Add only this change's allocated time to the existing value;
do not overwrite previous work or charge the full duration to multiple tasks.
Include the change's hours, task allocation, and updated totals in the PR.
Identify estimates as estimates and do not invent unmeasured durations.

For PRs into `preview`, verify the **Development** links and the board's
**Linked pull requests** column. A body mention alone is not that link.
For default-branch release PRs, do not add a closing reference or Development
link until issue closure is explicitly approved. Use non-closing references
such as `Part of #123` in the meantime.

## Verification

Both PR templates retain exactly one `Spec and architecture impact (required)`
section for the existing documentation checker. Complete it with applicable
document links and an explanation, or `Not applicable: <reason>`. Blank
templates are intentionally not passing PR descriptions.

The checker verifies the statement and local document paths; it does not prove
technical completeness, accessibility, human approval, or recorded task hours.
Review those against the actual change and evidence before checking the boxes.
