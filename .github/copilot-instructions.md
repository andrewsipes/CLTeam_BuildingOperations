For all planning, implementation, and review work, apply the
[target branch and backlog checks](../AGENTS.md#start-work-from-the-current-target-branch)
and [requirements and architecture rules](../AGENTS.md#specs-and-architecture).
Apply the [pull request rules](../AGENTS.md#pull-requests), including updating
and verifying an existing PR's description after pushing changes; comments
do not replace keeping the description current.
Every architecture change must update the affected architecture documents and
ADRs in the same change, not in a later follow-up. Review the
[data model](../docs/architecture/data-model.md) and
[data dictionary](../docs/architecture/data-dictionary.md); update affected
diagrams, access patterns, schema details, and normalization/embedding decisions,
or explain why they are unaffected. Never present proposed ADRs as accepted.
Apply the SQL documentation-to-code verification rule in
[AGENTS.md](../AGENTS.md#specs-and-architecture) before committing or opening a PR;
keep affected index rationale, execution-plan evidence and physical definitions
current, not just generated migrations.
Apply the runtime/toolchain consistency rule in
[AGENTS.md](../AGENTS.md#architecture-and-verification) before committing:
cross-check Docker, CI and helper pins with current setup/version guidance,
update affected documentation in the same change, and explain intentional
differences without rewriting historical evidence or changing unrelated pins.

When reviewing pull requests, compare the diff and tests with the applicable
acceptance criteria and linked documents. Flag unmet criteria and changed behavior
without a spec update, architecture changes without ADR or architecture
documentation updates, and unsupported "Not applicable" statements. Reference
the affected behavior and document in each finding. If evidence is missing,
say what you could not verify. A passing documentation check only validates
the statement and paths; it does not certify the change. Provide advisory
feedback only; human review and approval are still required.

Apply the root ARC-08 maintenance rule on every change: assess API impact and
keep [API conventions](../docs/architecture/api-conventions.md), applicable
specs, OpenAPI/client artifacts, and focused tests synchronized in the same
API-affecting change. Run the contract checker against the refreshed target
branch and inspect its coverage/gap report. Code generation and green tests
do not establish prose accuracy or complete legacy schema coverage. Document
unsupported headers honestly; do not add ETags, idempotency headers, or other
new runtime behavior merely to make a documentation check pass.
