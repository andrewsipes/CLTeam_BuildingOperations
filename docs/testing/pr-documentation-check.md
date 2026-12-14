# PR documentation check

Follow the [agent instructions](../../AGENTS.md) and use the **Spec and
architecture impact (required)** section in the PR body. Link any applicable
files under `docs/specs/`, `docs/adr/`, or `docs/architecture/` and explain
what changed or why the docs remain accurate. Use repository-relative
Markdown links or same-repository GitHub file links. For example:

```markdown
## Spec and architecture impact (required)

- [Maintenance lifecycle](docs/specs/m4-maintenance-lifecycle.md): the
  lifecycle is unchanged; this PR adds coverage for an existing transition.
```

If no spec, ADR, or architecture document applies, use
`Not applicable: <reason>` with a concrete explanation.

The **Spec and architecture impact** job runs on PRs into `preview` and
`main`, including when the PR description is edited. It fails on a missing
or empty assessment and checks recognized file links against the PR merge
checkout. It does not verify GitHub link refs or anchors, infer which docs
apply, or validate the truth of the assessment. Keep OpenAPI drift checks
and human review; neither is replaced by this job. A repository maintainer
can make the check required in branch rules after it runs successfully.
The template field and agent instructions landed in `preview` in
[#292](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/292).
When promoting this check to `main`, include that guidance as well.

Run the checker tests locally from the repository root:

```text
python3 -m unittest discover -s .github/scripts -p 'test_check_pr_documentation.py'
```

## Copilot review pilot

If [GitHub Copilot code review](https://docs.github.com/en/copilot/how-tos/use-copilot-agents/use-code-review)
is available, confirm that Copilot approvals are disabled in the effective
settings. Manually request a review on a draft or test PR whose description
links a spec but whose behavior change deliberately omits the update.
Check whether the review calls out the affected spec and behavior. Record
missed findings and false positives. Do not merge the deliberately incomplete
change. Keep Copilot advisory and human approvals required; do not make an AI
verdict a merge gate. Consider automatic review only after the pilot and
maintainer approval.
