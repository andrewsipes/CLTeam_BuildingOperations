# Building Operations agent instructions

## Architecture and verification

- The Next.js App Router frontend calls the ASP.NET Core API. Keep domain
  rules, resource authorization, and SQL Server access in the backend.
  Follow the [frontend instructions](frontend/AGENTS.md) when editing Next.js.
- Before changing backend module ownership or dependencies, read the
  [module boundary contract](docs/architecture/api-module-boundaries.md) and
  [Proposed API-style ADR](docs/adr/001-controller-modular-monolith.md).
  Keep the ownership/import table and executable boundary checks synchronized.
  Do not broaden an import allowlist merely to silence a failing check;
  document and review the intended collaboration. Shared persistence is not
  a separate security boundary.
- For backend endpoints, reuse MVC request validation and the central
  `ApiExceptionHandler` rather than formatting errors per controller. Use
  `400` for binding or request-validation failures, `422` for well-formed
  requests that violate a domain rule (such as reversed lease dates), and
  `409` for conflicts with existing state (such as an overlapping lease).
  Keep client-facing ProblemDetails free of rejected values, raw exception
  messages, and stack traces. Cover changed error contracts with integration
  tests, including the status, problem code, and correlation ID.
- For new or changed API endpoints that return JSON, declare the success
  response schema with `ActionResult<T>` or `[ProducesResponseType<T>(...)]`
  (for example, `Page<Notification>` for the inbox). `IActionResult` with
  `Ok(...)` alone does not document the body; leave `204 No Content` bodyless.
  Regenerate the OpenAPI document and client types using the
  [frontend guide](frontend/README.md#update-the-generated-api-client).
- Follow the [project setup](README.md) for Compose and database bootstrap.
  Use synthetic development data. Never put secrets, access tokens, or real
  resident data in source, prompts, tool calls, or review evidence.
- Before adopting an AI-suggested dependency, follow the
  [dependency-vetting checklist](docs/dependency-vetting.md) and record the
  exact-version evidence in the PR. A passing scan is not a license check.
  For any new external dependency not already declared by the project or
  provided by its existing framework/SDK, ask for explicit human approval
  for the package, exact version, and purpose before adding, installing, or
  using it. Link that approval in the PR description. Routine restores and
  use of existing framework APIs do not require new approval.
- Before committing a runtime, toolchain, dependency, OS/libc or build-command
  change, cross-check the actual Dockerfile, CI and helper-script pins against
  current local-development/setup guidance, dependency records and affected
  specs/ADRs. Verify bundled tool versions from the pinned release or image;
  do not assume a Node version also pins the same npm version everywhere.
  Update affected current guidance and the PR description in the same change.
  When local, CI, build/runtime or offline-cache tooling intentionally differs,
  explain each version's role and the reason for the difference rather than
  claiming they match or upgrading unrelated pins. Preserve dated historical
  evidence; add a dated superseding note where needed.
- From `frontend`, install with `npm ci`; validate changes with `npm run lint`,
  `npm run format:check`, `npm run typecheck`, `npm test`,
  `npm run test:server`, and `npm run build` as applicable. Use
  `./scripts/Test-Backend.ps1 -KeepResults` from the repository root for
  backend tests against isolated SQL. See the [frontend guide](frontend/README.md)
  for Node/npm versions and the local offline Compose build.

## Start work from the current target branch

- Before creating a worktree, fetch `origin/main` and `origin/preview`. For
  ordinary changes, create a local, requirement-based topic branch from the
  refreshed `origin/preview` and verify the new worktree starts at that commit.
  Do not disturb a dirty or conflicted checkout.
- Create or reopen a pull request only with the user's explicit permission.
  Requests to implement, remediate, commit, create a branch, or push a branch
  do not authorize a PR. If a PR is authorized, target `preview`; do not push
  directly to `preview` or `main` or use a shared feature branch as the integration target.
  Promote `preview` to `main` through a release PR. For a hotfix, branch from
  refreshed `origin/main`, open a PR into `main`, then merge `main` back into
  `preview` through a PR.
- Before planning, implementing, or reviewing any change, refresh and inspect both
  `origin/preview` and `origin/main` for the affected workflow. Also check the
  [project backlog](https://github.com/users/andrewsipes/projects/5/views/1)
  for relevant work items and their acceptance criteria, including Todo, In
  progress, Done, and closed items, and check overlapping open and merged PRs.
  Inspect the existing code, contracts, and regression tests, not just PR titles.
  If you cannot access the board, say so and ask for the relevant issues.
- Record both checked revisions, what will be reused or extended, and what
  behavior and tests must be preserved. If either branch moves
  before review is requested, recheck the affected areas. Comparing `main`
  does not require merging it into the topic branch.

## Specs and architecture

- For **every repository change**, assess impact on the
  [API conventions](docs/architecture/api-conventions.md) (ARC-08), even when
  the change originates in the frontend or shared code. If routes, verbs,
  parameters, pagination/filter/sort behavior, response schemas/statuses,
  errors, headers, retry/concurrency behavior, or date/money formats change,
  update affected conventions, specs, OpenAPI metadata/snapshot, generated
  client types, and focused tests **in the same change**. Preserve existing
  behavior unless a contract change was explicitly agreed. Do not claim ETag
  or idempotency-header support from JSON version/retry fields.
- Run `node --test scripts/api-conventions.test.mjs` and
  `node scripts/check-api-conventions.mjs --base origin/preview --report artifacts/api-conventions.md`
  for API-contract/checker changes, using the refreshed actual target branch
  (Main for hotfixes). Review the generated report and existing SQL-backed
  regression tests. Never silence compatibility failures by resetting the
  baseline or presenting existing metadata gaps as complete. For API-relevant
  PRs record results and changed evidence in the architecture-impact section;
  if unaffected, explain why. Unrelated changes do not require no-op edits to
  the conventions or these instructions.

- Before implementing or reviewing any change, identify and read the applicable
  [feature specs](docs/specs/README.md), ADRs in `docs/adr/`, and architecture
  docs in `docs/architecture/`. A work item's status or a spec's age does not
  make it irrelevant. Read later updates before relying on a pinned historical
  baseline.
- Apply all relevant acceptance criteria to new and changed work, even when
  the original work item is Done or closed. Preserve applicable behavior,
  contracts, and regression tests; status alone neither waives a requirement
  nor adds unrelated backlog work to the change. For superseded or not-planned
  items, verify the closure reason and any replacement before applying the
  old criteria.
- If a change overlaps active work, depends on an unresolved item, conflicts
  with an applicable requirement, or needs a deferral, identify the affected
  criteria and agree on scope with the maintainer before proceeding. Record
  the decision in the PR and update affected specs, contracts, and tests in
  the same PR when behavior changes. Add a dated or revision-pinned note
  rather than rewriting historical evidence. For example, a new dashboard
  widget must meet FE-C04's applicable view-state criteria even after FE-C04
  is Done; that does not require finishing an unrelated dashboard Todo.
- Assess architecture impact on every PR. Changes to service boundaries,
  persistence, authentication, caching, messaging, or deployment architecture
  must add or update the relevant ADR and architecture docs in the same PR.
  Do not mark a proposed decision accepted without approval.
- Assess the [SEC-01 threat model](docs/architecture/threat-model.md) on every
  PR, even after SEC-01 is Done. Changes to identity, authorization, data flows,
  personal data, uploads/exports, ingress, secrets/keys, storage, workers/caches
  or delivery authority must update affected threats, mitigations, evidence and
  residual-risk ownership in the same PR; otherwise explain why it is unaffected.
  Preserve stable threat IDs and distinguish verified controls from assumptions.
  Before the final capstone hand-in, include or link the exact final reviewed
  model revision in the actual submission index/README, or its canonical release
  record if that is the submission vehicle. This does not require a separate
  submission document or a new weekly release for every PR; model maintenance
  continues after the reviewed baseline work item is Done.
- For every design or architecture change, review
  `docs/architecture/data-model.md` and `docs/architecture/data-dictionary.md`.
  Update affected ERDs, module/access-pattern coverage, columns and types,
  nullability, keys/relationships/indexes/checks, and deliberate denormalization
  or embedding decisions in the same change as the implementation/migrations.
  Distinguish SQL constraints from application-only rules. If the model is
  unaffected, explain why in the PR's architecture section; do not silently
  leave stale diagrams or dictionary entries.
- For every SQL model, migration, index, or query-access-path change, compare
  the EF model and new migration/snapshot with the current SQL architecture
  docs before committing or opening a PR. Keep index key order/direction,
  uniqueness, INCLUDE columns and filters accurate in the data dictionary
  and module access-pattern coverage. Maintain the
  [indexing rationale and execution-plan evidence](docs/architecture/index-tuning.md)
  when affected, including write/storage and rollout trade-offs. Explain why
  unchanged ERD relationships or transaction/pooling boundaries remain valid.
  Preserve dated historical measurements rather than presenting them as new
  results. Generated migrations and passing tests do not replace this
  documentation-to-code verification.
- In the PR, link the applicable specs and ADRs and state what changed or why
  no update is needed. If no spec or ADR applies, say why. Reviewers must check
  these claims against the diff; flag missing or stale documentation even if
  tests pass. Copilot comments supplement, not replace, this check.

## Pull requests

- Before creating or reopening a PR, confirm that the user explicitly authorized
  that action. Do not infer permission from a request to commit or fix issues.
- After pushing changes to a branch with an existing open PR, update that PR's
  description to reflect the complete current diff, not just the latest commit.
  Keep the summary, behavior changes, architecture impact, validation commands
  and actual results, applicable screenshots, and task-hour totals current.
  Read the existing description and applicable PR template first; preserve the
  required headings, comments, checklist items, ordering, and still-valid content.
  Remove or correct stale claims and read the description back to verify the
  update. An issue or PR comment is not a substitute. Treat this maintenance as
  part of a commit-and-push request unless the user explicitly excludes PR
  updates; if excluded or blocked, report that the description remains stale.
  This does not authorize creating or reopening a PR.
- Use the [Appendix D contributor templates](docs/templates/README.md) for
  feature PRs, weekly release PRs, ADRs, and feature specs. Assign directly
  relevant tasks to the contributing engineer and record this change's
  allocated time in the linked tasks' **Hours Logged** field, not on the PR's
  project item; include the allocation and updated totals in the PR.
- Scope each PR to one coherent feature or work item. Keep the implementation,
  tests, and relevant documentation together. Split out unrelated work, not
  tests or prerequisites needed to verify the feature. There is no fixed
  line-count limit.
- For large PRs, explain the scope and why it belongs together, give reviewers
  a review order, and call out risks and validation evidence. Report generated
  changes such as lockfiles separately from hand-edited changes.
- Every PR must link its work item(s); release PRs must list all included work
  items. Verify the links and record the integration check before requesting
  review. For major features, link the pre-implementation spec as well.
  Include a work-item reference in Conventional Commit messages. Disclose
  material AI assistance. AI review does not replace human approval.

## Verify before closing work

- Comment on each directly affected issue at meaningful milestones. State what
  changed, link the commit or PR when available, and distinguish verified
  results from remaining work. Don't post updates to issues merely mentioned
  for context.
- Do not close an issue or mark its project item **Done** until every acceptance
  criterion, linked requirement ID, and required subtask on that issue is
  supported by evidence. Checking a box, merging a PR, or seeing green CI
  does not establish that the requirement is complete.
- Check the current target branch for the merged implementation and inspect
  the relevant code, tests, commits, and PRs. Verify behavior at the required
  level: a build or mock test does not prove a real-browser or deployed flow.
  Record the links and evidence checked in an issue comment.
- If anything is missing or unverified, leave the issue open and the board
  item out of **Done**. State what's missing and which check would establish
  completion. Even when all criteria are verified, ask for explicit user
  review and approval before closing the issue or moving it to **Done**.
  Use non-closing references such as `Part of #80` until closure is approved.
