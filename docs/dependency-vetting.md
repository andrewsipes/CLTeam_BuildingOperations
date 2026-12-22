# Vetting AI-suggested dependencies

Apply this checklist before adding or upgrading a dependency on an AI
recommendation, including development-only tools. It supports
[AI-06 (#227)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/227)
and the license policy in
[ARC-10 (#133)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/133).

1. **Check the need.** Look for an existing dependency, platform API, or
   repository helper before adding another package. Record what the package
   is for and whether it is needed at runtime, during development, or in CI.
2. **Verify identity and availability.** Confirm the exact name, including
   scope, and resolved version exist. Cross-check registry metadata against
   the official upstream docs or release. Use the project's configured feed
   for installation; do not switch feeds or execute an unverified suggestion.
3. **Check maintenance.** Link evidence such as a recent release, supported
   version policy, or upstream activity. Check whether the project is archived
   or the package is deprecated. If the maintenance evidence is unclear,
   flag it for human review before adoption.
4. **Check the exact license.** Verify the published artifact's license
   file or the license at the exact upstream version, not just a badge or
   the default branch. ARC-10 permits Microsoft products, OSI-approved open
   source, or jury-approved exceptions. Record the license, its source,
   and any obligations or exception. If allowed use cannot be verified,
   do not adopt the dependency until the gap is resolved.
5. **Get human approval before adding a new dependency.** For any new
   external dependency, including development, test, and CI tools, share
   the exact package/version, purpose, and vetting evidence with a human
   reviewer. Wait for explicit approval before adding it to a manifest,
   installing it, or using it. Automated checks and AI review are not
   approval. Routine restores of existing locked dependencies and use of
   APIs already provided by Next.js/React or the .NET framework/SDK do not
   require new approval. Adding an existing transitive package as a new
   direct dependency does require approval.

Record the package and resolved version, purpose and scope, registry/upstream
links, maintenance evidence, and license decision in the PR description. For
new dependencies, also record the human approval (reviewer, date, and link or
reference). If required approval is missing, stop before adoption; do not
infer it from a passing audit, framework ancestry, or approval of unrelated
work. Review
manifest and lockfile changes, including new transitives, and run the
normal dependency scans and relevant tests. Update the
[README license inventory](../README.md#dependency-licenses) when a listed
dependency changes. Audits are separate from identity, maintenance, and
license checks.

## Worked example: OpenAPI type generation

**Retrospective check, 2026-12-08.** [PR #291](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/291)
added `openapi-typescript@7.13.0` as a direct development dependency for
generating TypeScript types from the checked-in OpenAPI contract. The
[manifest](../frontend/package.json) and [lockfile](../frontend/package-lock.json)
at Preview `13c0c9e` pin that version; `main` at `aab77de` does not declare it.

| Check | Evidence |
|---|---|
| Identity and availability | The [exact npm release](https://www.npmjs.com/package/openapi-typescript/v/7.13.0) and [upstream release tag](https://github.com/openapi-ts/openapi-typescript/releases/tag/openapi-typescript%407.13.0) agree on the name and version. The published npm tarball matched both the registry SHA-512 and the project lockfile SHA-1; the check did not install or execute it. |
| Maintenance | The [upstream repository](https://github.com/openapi-ts/openapi-typescript) was not archived and reported activity on 2026-11-29. The tagged release documents changes for this version. |
| Exact-version license | The published tarball declares `MIT` and includes the matching license file. [MIT is OSI-approved](https://opensource.org/license/mit); retain the copyright and license notice if redistributing covered material. |
| Project validation | #291 records generated-type drift checks, frontend and backend contract tests, and green hosted CI. This documentation PR did not rerun them. |

This example verifies one exact dependency version. It does not establish
that vetting occurred before #291 merged. The README records the broader
ARC-10 inventory and checks that remain open.

## DB-C04 security pin

On 2026-12-10, the engineer explicitly approved adding
`Microsoft.Bcl.Cryptography` **10.0.16** as a direct runtime dependency in this
local engineering session, before the manifest change. It was already transitive
through the authentication/SQL dependency graph at vulnerable version 10.0.2.
This pin removes the ordinary restore/audit failure without disabling auditing.

The exact package was downloaded for metadata inspection through the configured
`packagefeedproxy.microsoft.io` NuGet feed, not installed or executed before
approval. Its published nuspec identifies version 10.0.16, MIT, and upstream
commit `70751fcf866e05a69b085a8d9e233b5da81aef80` in `dotnet/dotnet`.
The [license at that exact commit](https://github.com/dotnet/dotnet/blob/70751fcf866e05a69b085a8d9e233b5da81aef80/LICENSE.TXT)
was verified; retain its copyright/license notice when redistributing covered
material. Microsoft's [current security advisory](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)
names 10.0.16 as patched and documents the active security release.
The [exact package page](https://www.nuget.org/packages/Microsoft.Bcl.Cryptography/10.0.16)
and artifact agree on identity and version.

The existing runtime image is also patched to 10.0.16 and the SDK to 10.0.405,
using verified MCR digests: the standalone package pin alone does not patch the
deployed runtime. Normal audited build, SQL regression, and image smoke evidence
is recorded in the [DB-C04 runbook](architecture/migrations-and-seed.md).
This approval is for these exact changes, not future dependency additions.

## Team decision: Next.js transitive data

On 2026-12-08, the team accepted retaining these exact data packages
through the required Next.js stack without changing dependencies:

- `caniuse-lite@1.0.30001828` (CC-BY-4.0), brought in by Next.js and
  also by Browserslist in the Next.js lint toolchain.
- `language-subtag-registry@0.3.23` (CC0-1.0), brought in by
  `eslint-config-next` through `eslint-plugin-jsx-a11y` and `language-tags`.

See the [README inventory](../README.md#dependency-licenses) for the full
paths. This is a team decision to retain those versions on those paths,
not an OSI approval or a jury-approved ARC-10 exception. Recheck if the
version, relationship, or license changes. `mdn-data@2.27.1` comes through
jsdom and is not covered by this decision. Data-scope treatment and
released-image component and notice verification remain open under ARC-10.

## SEC-08 direct CI installer (review-stage approval)

On 2026-12-15 the engineer explicitly chose:
**"Preserve the CLI refactor and approve direct use of the exact setup-trivy
commit above"**, referring to
`aquasecurity/setup-trivy@3fb12ec12f41e471780db15c232d5dd185dcb514`
(v0.2.6), installing the project's existing Trivy **0.70.0**.
The [SEC-08 review discussion](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/343#discussion_r4935649450)
and PR dependency section record the approval and scope.

| Check | Exact evidence / decision |
| --- | --- |
| Need and scope | Install the same Trivy CLI before the new image-secret/context gates, then reuse it for existing vulnerability steps. This is a new direct CI action reference, not a new app dependency or scanner version. No scanner container or additional socket mount remains in the implementation. |
| Identity | The existing [pinned trivy-action](https://github.com/aquasecurity/trivy-action/blob/ed142fd0673e97e23eac54620cfb913e5ce36c25/action.yaml) already references this exact installer commit internally. Direct use pins the same commit, not a mutable action tag. |
| Maintenance | [Installer upstream](https://github.com/aquasecurity/setup-trivy) was active/not archived when checked on 2026-12-15; its last reported push was 2026-11-09. [Trivy v0.70.0](https://github.com/aquasecurity/trivy/releases/tag/v0.70.0) is the existing selected release, not a claim that it is the latest or a blanket approval of upgrades. |
| Exact-version license | Both the [installer at the pinned commit](https://github.com/aquasecurity/setup-trivy/blob/3fb12ec12f41e471780db15c232d5dd185dcb514/LICENSE) and [Trivy v0.70.0](https://github.com/aquasecurity/trivy/blob/v0.70.0/LICENSE) were verified as Apache-2.0. Retain applicable license/copyright/NOTICE material if redistributing covered artifacts; the CI tooling is not added to application images. |
| Approval timing | **Review-stage approval**, after the earlier implementation/prototype had been used. This does not retroactively establish pre-adoption approval. A proposed Docker distribution was separately considered and approved, then superseded by the engineer's explicit choice to preserve the published CLI refactor. |

This approval is limited to that direct action commit, the existing CLI version,
and SEC-08 validation/delivery gates. It does not approve future dependencies,
live credential rotation, unrelated Docker resources or cloud access changes.
