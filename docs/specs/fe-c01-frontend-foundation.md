# FE-C01: Bring the existing workflows onto Next.js

- Status: Proposed; no implementation approved by this document.
- Requirement: [FE-C01 (#80)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/80)
- Decision: [ADR 006: Next.js frontend baseline](../adr/006-nextjs-frontend.md)

## Spec lifecycle

The capstone requirements call for a versioned spec before implementation
(AI-03) and include feature specs in the final documentation set (DEL-03).
Keep this spec in the repository. While FE-C01 is active, update it when scope,
contracts, or acceptance criteria change, and link the implementation PRs and
verification. At completion, record the final outcome and any deferred work,
then keep this as a record of FE-C01. The README and ADR describe the ongoing
setup and architecture; this spec is not a second runbook.

## Goal and starting point

Use Next.js App Router as the frontend foundation while preserving the working
application and Rancher deployment. The following revisions are comparison
anchors, not a substitute for checking current branch heads before editing:

- [Application behavior: `main` at `c57ba9b`](https://github.com/andrewsipes/CLTeam_BuildingOperations/commit/c57ba9b79fea962747f1374fe632efeb53cf10ae)
  ([PR #153](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/153)).
- [Next.js foundation: `preview` at `4e578e2`](https://github.com/andrewsipes/CLTeam_BuildingOperations/commit/4e578e29ced960cb83023467240417dd04541a48)
  ([PR #78](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/78)).

Start the integration branch from current `main`. Apply the Next.js foundation
from `preview` to that branch; do not replace the implementation on `main`
with the scaffold. Reconcile shared branch ancestry separately after local
validation and review.

Keep existing capabilities, not scaffolding. Leave new features, route
redesign, caching upgrades, and application-wide styling out of this change.
No new API routes, API payload changes, SQL schema changes, or domain-rule
changes are planned.

## Contracts to preserve

| Surface | Required behavior |
|---|---|
| Workspace | Preserve sign-in and sign-out, role-aware navigation, selected building, refresh behavior, and form state. Preserve existing screen and detail links or provide a tested compatibility path. The API remains the authorization boundary. |
| Product flows | Carry forward properties and maps, residents and leases, maintenance and attachments, readings and billing, announcements and notifications, administration, audit, exports, and dashboards. Preserve existing error and empty states. |
| Same-origin API | Keep `/api/v1`, `/openapi`, and `/health` forwarding and `/config.json` runtime behavior. Preserve methods, query strings, cookies, CSRF, status codes, correlation IDs, and upload/download behavior. Upstream failures must return an explicit error, not an app page. Configuration must expose only public values. |
| Deployment | Keep the existing Rancher Compose topology, readiness checks, local ports, and database volume. Serve the built app and assets through the production image. Do not reset or reseed an existing database to verify the port. |
| Sessions | Preserve development-only cookie sign-in and CSRF behavior. The integrated application uses server-side Entra authorization-code/PKCE and revocable cookie sessions instead of browser-stored tokens. Real-tenant acceptance and release sequencing remain separate checks under [SEC-02](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/131). Do not silently disable Entra or release the migration with browser-stored access tokens. |

## Review slices

1. **Spec and ADR:** Confirm scope, behavior, and verification. No code change.
2. **Foundation and checks:** Reuse the App Router baseline. Bring forward
   strict TypeScript and explicit lint/format checks without dropping the
   current frontend tests, backend CI, image scans, or deployment checks.
3. **Runtime and workspace:** Port the same-origin boundary, then the workspace
   shell and existing screens in coherent groups. Keep each group with its
   regression tests. Stage behind the existing working entry point wherever
   needed so unfinished paths are not exposed.
4. **Cutover and promotion:** Switch the production entry point only when the
   parity checks pass. Confirm the branch reconciliation strategy with the repo
   owner first. Preserve merge ancestry when bringing the reconciliation into
   `preview`; don't force-push or treat PR #78's earlier green run as evidence
   for the combined app. Promote verified `preview` through the release PR.

Aim for 100-250 hand-edited changed lines per PR, including tests and deletions,
with 400 as the review ceiling. Report generated lockfiles separately. Pause
for review after every slice; if a change does not fit, split it before opening
a PR rather than hiding changes. Do not split off the tests for a behavior
change into an unrelated later PR.

## Acceptance evidence

- [ ] Clean dependency install, explicit lint and formatter checks, strict
  type-checking, frontend tests, and production build pass on the combined
  revision. Record the exact commands and CI run.
- [ ] Existing sign-in, workspace refresh, maintenance access, payment retries,
  billing preview invalidation, and host/proxy regression tests still exercise
  equivalent behavior after the port.
- [ ] A clean, isolated Rancher deployment starts from the production image.
  Run `.\scripts\Test-LocalApplication.ps1` for the HTTP path and
  `.\scripts\Test-Backend.ps1 -KeepResults` for the real-SQL backend suite.
  Record any checks that could not be run.
- [ ] In a real browser, verify local sign-in and sign-out, building selection,
  and representative map, maintenance, and billing workflows with synthetic
  data. Confirm supported Entra behavior separately and verify that no access
  tokens are persisted in browser storage before promotion. Local administrator
  checks do not prove Entra or multi-role acceptance.
- [ ] No changes to backend contracts or business rules. The PR links this spec
  and ADR and records the exact verified revision, checks not run, and any
  remaining deferred work.
