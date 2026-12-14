## What and why

<!-- One paragraph explaining what changed and why. Reference requirement IDs, for example "Implements M4-03, BE-C05", and link the spec for major features. -->

## Linked work item

<!-- Link all relevant tasks and requirement IDs. Use non-closing references such as "Part of #123" until issue closure is explicitly approved. Assign the relevant tasks to the contributing engineer without removing existing assignees. -->

- [ ] For a PR into `preview`, link the issues in the PR sidebar under **Development** and verify they appear in the board's **Linked pull requests** column.

<!-- A body reference alone does not populate the board column. For a PR into the default branch, add a Development link only after issue closure is approved: merging can automatically close linked issues. -->

## Type

<!-- Keep the applicable change type. -->

feature | fix | refactor | test | docs | chore | ci | perf

## How was it tested?

- [ ] Unit / integration / component / E2E tests added or updated, or their omission justified.
- Automated checks and results:
- Manual steps and screenshots (embed synthetic UI screenshots in this description; explain if not applicable):
- Not verified and why:

## Database changes

none | migration <name> | data fix (describe)

<!-- Include deployment order, existing-data/backfill effects, and rollback implications where applicable. -->

## Security and privacy

<!-- Describe effects on authorization, personal data, inputs, and secrets. "None" is a valid answer. For dependency changes, include the exact-version evidence required by docs/dependency-vetting.md. -->

## Dependency changes (AI-06 / ARC-10)

<!-- For each new external dependency, record the exact package/version, purpose, registry/upstream identity, maintenance and license evidence, and who approved adoption, when, and where. Approval is required before adding, installing, or using it. For AI-suggested upgrades, record the exact-version vetting evidence. Write "None" if no dependencies changed. -->

## AI assistance

- [ ] None
- [ ] Minor (completions)
- [ ] Material

<!-- For material assistance, name the tools and modes, explain what was generated, and describe how you verified it. Record relevant corrections and anything not verified. AI review does not replace human approval. -->

## Checklist

- [ ] CI green; actual results and remaining verification gaps recorded above.
- [ ] Docs/ADR updated, or the explanation in the architecture-impact section is supported by the diff.
- [ ] No secrets or real resident data included.
- [ ] Accessibility checked for UI changes, or not applicable with a reason.
- [ ] Effort logged in the linked task's **Hours Logged** field, not the PR's project item.

<!-- Record the hours spent on this change and the task(s) charged. Add to existing task hours rather than overwriting them; allocate the time once across relevant tasks instead of charging the full total to each. State if the duration is estimated. -->

- Hours spent on this change:
- Task allocation and updated totals:

## Existing behavior and integration

<!-- Follow AGENTS.md. Record the checked preview/main revisions, relevant work items and acceptance criteria regardless of status, and the evidence that the diff meets them. Note preserved behavior and tests, resolved overlaps, and any agreed deferrals. Link to the spec if it already records this evidence. -->

## Spec and architecture impact (required)

<!-- Link applicable specs and ADRs regardless of work-item status. For each, state what changed or why it remains accurate. If none apply, explain why. Document architecture changes in the ADR and affected architecture docs in this PR. See AGENTS.md. -->

- [ ] Reviewed `docs/architecture/data-model.md` and `docs/architecture/data-dictionary.md`; updated affected diagrams, access patterns, schema details and normalization/embedding decisions in this change, or explained above why the model is unaffected.

## Before requesting review

<!-- Keep this PR to one feature or work item. For large changes, explain why they belong together, give a review order, and identify risks and generated changes. For preview-to-main promotions, use .github/PULL_REQUEST_TEMPLATE/weekly_release.md instead. -->
