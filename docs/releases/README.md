# Release checklist and records

Part of [OPS-C08 (#123)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/123).
The release captain and reviewer own the recurring human steps below. Local
generation never tags, pushes, publishes, deploys, or marks a task Done.

## Local draft generation

Use PowerShell 7+ and Git; no additional packages or authentication are required.
From the repository root, refresh the evidence before preparing a new release:

```powershell
git fetch origin main preview --tags
.\scripts\New-ReleaseNotes.ps1 -Version v0.2.0 -To origin/main -OutputPath "$env:TEMP\clteam-v0.2.0-notes.md"
```

The version above is illustrative, not an instruction to release v0.2.0.
Generation succeeds only after Main has commits after its preceding release.
It rejects existing tags, so do not use v0.1.0 to regenerate the historical
release as a new one. Use the existing published notes for historical records.

The generator selects the nearest stable release tag in the selected commit's
Main first-parent history, including annotated tags. If several versions tag
that commit it selects the highest. With no preceding tag it produces initial
release notes. Use `-FromTag v0.1.0` only to deliberately select an earlier
baseline; it must still be a Main ancestor. The new version must be greater
than every release version in the selected Main history.

`-To` accepts a commit or ref, but it must resolve to Main first-parent
history, not an unmerged Preview candidate or a merged side-branch commit.
Preparation before promotion can update the template and record with pending
values; final notes and source validation wait for the real Main merge.
This does not require promoting Main just to implement OPS-C08.

The output contains the exact source/baseline commits and non-merge commit
subjects. Review it for meaningful highlights, omitted work-item references,
migration impact, sensitive material, known issues, and rollback. It is not
automatic proof of acceptance or a replacement for the release PR.
Existing output files are never overwritten; choose a fresh path for a rerun.
Run `.\scripts\Test-ReleaseNotes.ps1` to exercise the tool using disposable
synthetic repositories, without remote writes.

## Recurring team release checklist

1. **Prepare the weekly release PR.** Use the
   [weekly template](../../.github/PULL_REQUEST_TEMPLATE/weekly_release.md).
   Name the captain, week, planned version, included work items, migration/data
   effects, known issues, Preview checks, and rollback owner/plan. Do not
   treat an included issue as accepted or close it automatically.
2. **Review and approve.** Review CI and Preview evidence for the exact revision.
   Obtain the required independent human approval. Complete the normal
   Preview-to-Main promotion under repository governance when the team is
   ready to release; OPS-C08 implementation itself performs no promotion.
3. **Generate and review final notes.** Fetch Main and tags, identify the resulting
   Main commit, and generate notes using the intended new version and exact
   `-To` commit. Review the range and replace raw commit descriptions with
   accurate user-visible highlights. Recheck remote tags before tagging;
   the local generator cannot detect tags that have not been fetched.
4. **Create the approved SemVer tag.** The authorized maintainer creates and
   pushes the reviewed `vMAJOR.MINOR.PATCH` tag on that exact Main commit.
   Never tag Preview, reuse/move an existing version, or bypass protected tags
   or Release approval. The generator performs none of these writes.
5. **Verify the published pair.** Under
   [OPS-C05](../specs/ops-c05-release-publishing.md), review the exact version's
   publishing run, both image scans, controlled migrations, startup, and smoke
   results. Copy both registry references/digests from successful verification,
   not from local image IDs or an unrelated Preview run.
6. **Complete one record per version.** Copy the
   [record template](release-record.template.md) to
   `docs/releases/<version>.md`. Keep one canonical record, link reviewed notes,
   and update it rather than creating duplicate records. Record deployment
   target/revision/time/approval/evidence if hosted; otherwise say
   `not applicable` and explain why. Include rollback compatibility and
   validation. A published-source record can remain pending for images, but
   must not claim rollout or full pipeline completion.
7. **Publish and reconcile.** The captain publishes the reviewed GitHub Release
   notes and links its canonical version record. In a source-record PR, use a
   commit-pinned record URL after that PR is merged, never an unmerged branch
   URL. Verify the stored tag, notes, image references, and deployment status
   agree. Log allocated hours once on the task. Obtain explicit engineer
   approval before closing OPS-C08 or moving it to Done.

## Record states and evidence

Use `verified`, `pending`, or `not applicable` for each outcome. `verified`
requires an evidence link and exact artifact/commit identity; `pending`
names the gap and next owner/action; `not applicable` explains why the
requirement does not apply. Deployment is conditional; published images and
their verification cannot be marked not applicable merely because hosting
is local. Preserve dated historical results instead of replacing them with
results from a later version.

| Version | Canonical record | Published notes | State |
|---|---|---|---|
| v0.1.0 | [Historical sample](v0.1.0.md) | [GitHub Release](https://github.com/andrewsipes/CLTeam_BuildingOperations/releases/tag/v0.1.0) | Source/tag/notes verified; published-image evidence pending; no hosted target established |
| v0.2.0 | [Week 2 record](v0.2.0.md) | [GitHub Release](https://github.com/andrewsipes/CLTeam_BuildingOperations/releases/tag/v0.2.0) | Source/tag, published images, scans, and isolated smoke verified; no hosted rollout in scope |
| v0.3.0 | [Week 3 record](v0.3.0.md) | Pending publication after record merge and tagged-image verification | Source/tag verified; Release publication blocked by High frontend libc finding; image verification and hosted deployment pending |

OPS-C05 owns publishing and runtime verification. These records consume its
evidence; they do not add a second image pipeline or claim its acceptance.
