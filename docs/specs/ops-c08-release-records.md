# Spec: OPS-C08 release notes and records

- Spec author: GitHub Copilot, for engineer review, 2026-12-13.
- Work item: [OPS-C08 (#123)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/123).
- Implementation: `ops-c08-release-records`, for review into Preview; no release
  or deployment is authorized.

## Problem and users

The release captain needs repeatable draft notes and a record connecting each
version to its source, images, verification, and deployment when hosted.
The team checklist owns approval, tagging, and publication. This change does
not promote Preview to Main, publish images, deploy, or close the work item.

## Existing behavior and integration plan

Checked `origin/preview` at `e5327bb930099c1c58d08156a8bd7b46b83968ac`
and `origin/main` at `aab77de6d2835ee912275f60838b47f1be38e484`.
The isolated `ops-c08-release-records` branch starts at that Preview revision.
The project item is In progress and its Hours Logged field was blank.

Reuse the Appendix D.2 weekly release template and the published
[v0.1.0 record](https://github.com/andrewsipes/CLTeam_BuildingOperations/releases/tag/v0.1.0)
from [PR #289](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/289).
Preserve the tag and historical evidence, including missing published images.
The [OPS-C05 publishing spec](ops-c05-release-publishing.md),
[image delivery architecture](../architecture/image-delivery.md), and
Proposed [ADR 008](../adr/008-acr-release-publishing.md) retain ownership of
image build, scanning, approval, publication, and smoke testing. No pipeline
or application architecture change is needed.

## Acceptance criteria (Given / When / Then)

- Given a new `vMAJOR.MINOR.PATCH` and a selected commit on refreshed
  `origin/main` first-parent history, when the local generator runs, then it
  writes reviewable notes from the preceding release tag through that commit.
- Given an initial release with no preceding release tag, when the generator
  runs, then it lists the selected commit's history and labels the baseline
  as the initial release.
- Given malformed or duplicate versions, an off-Main or merged side-branch
  commit, invalid history, a non-increasing version, a shallow clone, or an
  existing output file, when generation is attempted, then it fails explicitly
  without overwriting evidence or changing refs.
- Given a weekly release, when the team follows the template and checklist,
  then it records notes, work items, migration effects, verification,
  image tags/digests, conditional deployment, and rollback.
- Given v0.1.0, when reading the sample record, then published source/tag/notes
  evidence is distinguished from pending image verification and a hosted
  deployment that is not applicable because no target was established.

## API contract and data changes

None. The reviewed SQL data model and dictionary are unaffected: no endpoint,
table, migration, authentication, runtime configuration, or deployment behavior
changes. No ADR is accepted or superseded.

## Edge cases and failure modes

Use the publishing workflow's stable numeric version format and first-parent
Main boundary. Support annotated tags, choose the highest version when several
tags identify the same baseline commit, and require an explicitly selected
baseline tag to be an earlier Main ancestor. Git history generates a draft,
not proof that work items are accepted or artifacts were published.
The generator is offline and cannot certify remote freshness; the checklist
requires fetching Main and tags before running it and rechecking before tagging.
Pending and not-applicable states require a reason and must not read as success.

## Test plan

Use disposable Git repositories to exercise actual history and the script CLI:
normal/initial releases, explicit and automatic baselines, annotated tags,
malformed/duplicate/non-increasing versions, unknown refs, off-Main and
merged side-branch commits, non-ancestor baselines, shallow history, and output
overwrite protection. Verify refs and repository status are unchanged.
Run the existing PR-documentation tests and `git diff --check`.
No Docker, Azure sign-in, image publication, or hosted deployment is needed.

## Local verification (2026-12-13)

- `.\scripts\Test-ReleaseNotes.ps1`: PASS, 24 scenarios using actual disposable
  Git histories, including unmerged and merged side-branch rejection.
- PowerShell parser: PASS for both new scripts.
- `git diff --check`: PASS; additional whitespace checks include untracked files.
- Local document links: PASS, 30 links across the changed/new documents;
  the weekly template retains exactly one required architecture-impact section.
- Existing Python PR-documentation unit tests were not run because Python is
  unavailable on this machine. The checker itself is unchanged; template
  structure and local links were checked independently without new dependencies.
- No application, database, image, or hosted tests were run for this
  release-documentation/local-tooling change.

## Open dependencies

OPS-C05 still owns successful SemVer publication, pulled-image migration/smoke
evidence, and verified registry digests. The sample must not manufacture those
results. Issue closure and Done status still require engineer approval.
