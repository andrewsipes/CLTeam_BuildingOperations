# Feature spec: OPS-C05 Release publishing

- Work items: [OPS-C05 (#120)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/120)
  and [OPS-C07 (#122)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/122).
- Baselines checked: `preview` at `31e900b` and `main` at `aab77de`.

## Scope and integration

Keep the existing Preview SHA publishing flow from #294 and #300. Add a
versioned ACR publishing path for Release; this does not deploy a hosted
application or change how the team creates release records (#123).

## Acceptance criteria

- A push of `vMAJOR.MINOR.PATCH` must build the exact tagged commit. Reject
  malformed version tags and commits outside `main`'s first-parent history
  before publishing.
- Release requires the PR CI checks against that commit and scans the exact
  web and API images to publish. Unfixed High/Critical findings are blocking
  unless an approved, scoped, unexpired exception applies.
- Release uses the separate, approval-protected `acr-release` environment and
  registry-scoped Azure federation. Never reuse Preview federation or add a
  client secret.
- Push the matching pair under the version tag, pull it from ACR, apply
  migrations to disposable SQL before app startup, and verify HTTPS, admin
  provisioning, and synthetic seed. Retain vulnerability reports and record
  the verified registry digests.

## Contracts and verification

No application API, auth, schema, or storage change. Reuse the tagged Compose
contract, isolated smoke script, tests, and scan policy. Check valid and invalid
tags, off-main and side-branch commits, the publish gate, and Preview
regression. A real GitHub run from an approved `main` tag is required before
claiming Release acceptance. Do not create or move a release tag to test this PR.
