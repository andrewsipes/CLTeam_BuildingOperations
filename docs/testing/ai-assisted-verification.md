# AI-05: Verify AI-assisted changes

Work item: [AI-05 (#226)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/226).
This record describes evidence checked on 2026-12-08 against
[`preview` at `78fe897`](https://github.com/andrewsipes/CLTeam_BuildingOperations/commit/78fe897fb14838493a2ddbc52851a1696c0a017c)
and [`main` at `aab77de`](https://github.com/andrewsipes/CLTeam_BuildingOperations/commit/aab77de6d2835ee912275f60838b47f1be38e484).
The two changes below are merged in Preview, not in that Main release.

## Human review, tests, scans, and scope

| Change and disclosed AI assistance | Review scope | Verified evidence |
|---|---|---|
| [#295: PR documentation checker](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/295). Copilot assisted with the implementation and tests. | One workflow change: checker, tests, workflow, and guidance together. No application changes. | [Human approval](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/295#pullrequestreview-6244775921), [hosted checker tests](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/48097050934), and [passing app CI and scans](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/48097050883). |
| [#296: local read cache](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/296). Copilot assisted with cache changes and validation. | One BE-C07 feature: cache behavior, transaction boundaries, code, tests, [spec](../specs/be-c07-read-cache.md), and [ADR](../adr/005-local-read-cache.md). | [Human approval](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/296#pullrequestreview-6244787939) and [passing app CI and scans](https://github.com/andrewsipes/CLTeam_BuildingOperations/actions/runs/48100369242). The PR records 133 real-SQL tests and a [local browser walkthrough](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/103#issuecomment-7521962448), not a deployed Release check. |

On both PRs, frontend build/test/audit, API build/audit/SQL tests, Compose
smoke/image scans, and secret scanning passed. These results apply to the
reviewed revisions; they do not establish that every historical PR used
these gates or that every relevant CI check is required by branch rules.

## Negative control: a test catches a broken guard

The checker from #295 must reject a PR that links both an existing spec and a
nonexistent ADR. To verify the AI-assisted test exercises that behavior, copy
the [checker](../../.github/scripts/check_pr_documentation.py) and
[test module](../../.github/scripts/test_check_pr_documentation.py) into a
temporary directory. Run this command there before and after removing only
`or not path.is_file()` from the path validation, then restore the copy and
run it again:

```text
python3 -B -m unittest -v test_check_pr_documentation.CheckDocumentationTests.test_rejects_any_missing_document_even_with_valid_link
```

Observed **pass → fail → pass** (exit codes 0, 1, 0). With the guard removed,
the checker returned an empty error list for the missing ADR and the test
failed when it tried to read the expected diagnostic. All six checker tests
passed again against the unmodified Preview code. The temporary copy was
removed; no product or workflow change was kept.

For future AI-assisted changes, use the [workflow prompt](../../.github/prompts/extend-workflow-with-tests.prompt.md)
to show that a targeted test detects the intended regression when practical.
Keep tests and related docs with the change, and split unrelated work so
humans can review it. A negative control demonstrates that particular
regression; it does not replace a build, full suite, scan, or human review.
