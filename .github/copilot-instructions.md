For all planning, implementation, and review work, apply the **Specs and architecture**
section of [AGENTS.md](../AGENTS.md#specs-and-architecture). Every architecture
change must update the affected architecture documents and ADRs in the same
change, not in a later follow-up. Review the
[data model](../docs/architecture/data-model.md) and
[data dictionary](../docs/architecture/data-dictionary.md); update affected
diagrams, access patterns, schema details, and normalization/embedding decisions,
or explain why they are unaffected. Never present proposed ADRs as accepted.

When reviewing pull requests, apply the **Specs and architecture** section of
[AGENTS.md](../AGENTS.md#specs-and-architecture). Find the relevant feature specs, ADRs, and
architecture docs even when their work items are closed or marked Done.
Compare the diff and tests with the linked documents. Flag changed behavior
without a spec update, architecture changes without ADR or architecture
documentation updates, and unsupported "Not applicable" statements. Reference
the affected behavior and document in each finding. If evidence is missing,
say what you could not verify. A passing documentation check only validates
the statement and paths; it does not certify the change. Provide advisory
feedback only; human review and approval are still required.
