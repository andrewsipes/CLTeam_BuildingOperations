# Release record: <vMAJOR.MINOR.PATCH>

Copy to `docs/releases/<version>.md`. Replace every placeholder and retain
explicit gaps. Follow the [team checklist](README.md). One record per version;
neither this template nor a source tag proves image or deployment acceptance.

## Identity and notes

| Field | Value | State and evidence / reason |
|---|---|---|
| Version and Main commit | <tag; full commit SHA> | <tag URL and first-parent validation> |
| Previous release | <tag or initial release> | <baseline URL / reason> |
| Release PR and captain | <PR URL; owner> | <review/approval evidence> |
| Reviewed notes | <GitHub Release URL; publication UTC> | <verified or pending; link the generated draft in the PR> |
| Included work | <work-item IDs and change summary> | <scope, not automatic acceptance> |

## Images and verification

| Outcome | State | Exact reference and evidence / reason |
|---|---|---|
| Frontend | pending | <registry/repository:version AND registry/repository@sha256:digest; run URL> |
| Backend | pending | <registry/repository:version AND registry/repository@sha256:digest; run URL> |
| Scans and tagged-commit CI | pending | <run URLs, exact commit, results, approved exceptions if any> |
| Controlled migrations and startup | pending | <published image pair; run URL; commands/results; migration baseline> |
| Published-image smoke | pending | <same pair; run URL; timestamp and result> |

Local Docker image IDs are not registry digests. Do not substitute Preview
SHA images for a SemVer release pair. For every pending row, identify the owner
and exact evidence required next.

## Deployment

- State: <verified / pending / not applicable>.
- Hosting target/environment and deployed version: <value or reason no target applies>.
- Approval, deployment UTC, and evidence: <links and observed results, or pending reason>.
- Next owner/action: <required for pending; otherwise explain why not applicable>.

Publication and an isolated image smoke test do not establish hosted deployment.

## Migrations, known issues, and rollback

- Migration/data delta and compatibility: <names, order, backfill, irreversible effects, or None with scope>.
- Known issues and verification limits: <remaining gaps; never infer no issues from green CI>.
- Rollback owner and prior paired images/configuration: <verified baseline or explicit gap>.
- Data protection/recovery requirements: <backup, migration compatibility, preserved data>.
- Rollback validation: <commands, expected results, and whether actually executed>.

## Record verification

- Evidence checked on: <UTC date>.
- Source/tag/notes result: <verified / pending with reason>.
- Image/publication result: <verified / pending with reason>.
- Hosted-deployment result: <verified / pending / not applicable with reason>.
- Remaining acceptance actions and owners: <list or None, with scope>.
- Issue closure / Done approval: <not requested, pending, or evidence of explicit approval>.
