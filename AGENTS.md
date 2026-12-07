# Building Operations agent instructions

## Architecture and verification

- The Next.js App Router frontend calls the ASP.NET Core API. Keep domain
  rules, resource authorization, and SQL Server access in the backend.
  Follow the [frontend instructions](frontend/AGENTS.md) when editing Next.js.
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
- From `frontend`, install with `npm ci`; validate changes with `npm run lint`,
  `npm run format:check`, `npm run typecheck`, `npm test`,
  `npm run test:server`, and `npm run build` as applicable. Use
  `./scripts/Test-Backend.ps1 -KeepResults` from the repository root for
  backend tests against isolated SQL. See the [frontend guide](frontend/README.md)
  for Node/npm versions and the local offline Compose build.

## Start work from current main

- Before creating a worktree, refresh and check `main` against `origin/main`.
  Fast-forward a clean local `main` if using it; otherwise fetch and branch
  directly from the refreshed `origin/main`. Verify the new worktree starts
  at that commit. Do not disturb a dirty or conflicted checkout.
- Before implementing or reviewing an agent or user change, check the
  [project backlog](https://github.com/users/andrewsipes/projects/5/views/1)
  for relevant **In progress** and **Done** items. Read their acceptance
  criteria and check the merged code, tests, and linked PRs or commits.
  If you cannot access the board, say so and ask for the relevant issues.
- Preserve verified behavior and account for work already underway. If the
  proposed change conflicts with a requirement or exposes a gap, flag it
  before proceeding and agree on the scope with the user. For example, a
  routing refactor should preserve verified sign-in behavior and its
  regression checks rather than silently replacing them.

## Pull requests

- Keep each PR to one coherent, independently reviewable change. Aim for
  **400 hand-edited changed lines or fewer**, counting additions and deletions,
  including tests. Report generated changes such as lockfiles separately.
- Split larger work into working slices rather than separating a behavior change
  from its tests. If the PR still needs to exceed 400 lines, explain why splitting
  would make it harder to review or leave an unsafe intermediate state. Call
  out the diff size, review order, and validation evidence in the description.
- Link the work item and the spec for major features. Disclose material AI
  assistance. AI review does not replace human approval.
- References: [Google's Small CLs guide](https://google.github.io/eng-practices/review/developer/small-cls.html)
  emphasizes one self-contained change; [SmartBear's code review guide](https://smartbear.com/learn/code-review/best-practices-for-peer-code-review/)
  recommends reviewing 200-400 lines at a time. The 400-line target is this
  project's review guideline, not an industry-wide threshold.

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
