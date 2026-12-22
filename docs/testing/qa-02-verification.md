# QA-02: verification at every required test level

Part of [QA-02 (#217)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/217).
This runner collects execution evidence; it does not replace the risk-based
strategy required by QA-01, branch-rule verification in QA-03, or human acceptance.

## Run and interpret

Use the existing Node/npm, PowerShell 7.5+, Rancher dockerd, .NET test-image
and Playwright prerequisites in the [root guide](../../README.md#tests) and
[frontend guide](../../frontend/README.md). Restore existing dependencies with
`npm ci` from `frontend` when absent; install the existing Playwright Chromium
browser if needed. No new package is introduced. Use the supported Node version;
the runner does not silently change Node options or package feeds.

```powershell
git fetch origin main preview --tags
.\scripts\Test-QA02.ps1
```

This executes the complete existing isolated-SQL backend suite, component suite
and production website/proxy tests. It writes unique, ignored
`artifacts/qa-02/<run>/report.json` and `report.md` files, then fails explicitly
if any required evidence is failed or pending. Reports identify the checkout
commit and whether it has uncommitted changes; a dirty checkout is not an
immutable tested source and keeps the overall result pending. The Markdown
summary is not a substitute for the JSON details or original test output.

For versioned smoke, supply the existing registry prefix, a full Preview commit
tag, a stable Release version and its exact Main commit:

```powershell
.\scripts\Test-QA02.ps1 -ImagePrefix <registry/image-prefix> `
  -PreviewCommit <40-character-preview-commit> `
  -ReleaseVersion <vMAJOR.MINOR.PATCH> -ReleaseCommit <40-character-main-commit> `
  -ManualEvidencePath <completed-local-attestation.json>
```

Placeholders must be replaced with actual published versions. Registry
authentication must already be authorized/configured; the runner neither signs
in nor tries another authentication route. It reuses
[`Test-PublishedImages.ps1`](../../scripts/Test-PublishedImages.ps1) **without**
`-LocalImages`, pulling both versions and using uniquely isolated projects,
synthetic SQL, dynamic loopback ports and the existing browser scenarios.
It never restarts the retained application or seeds a hosted database.
Release source must match its existing tag and Main's fetched first-parent
history. Reports record both OCI revision labels and registry digests.
This rerun is functional smoke, not proof of vulnerability scans, independent
publication approval, artifact signatures or a hosted rollout; retain the
version's publishing-run evidence separately under OPS-C05.

## Evidence mapping

| Required level | Existing execution/evidence | Limits |
|---|---|---|
| Unit | Backend `DomainTests` plus `npm run test:server` | Named representative execution, not a coverage-percentage claim |
| Real-database integration | `ApiTests` through the full `Test-Backend.ps1` suite | Real disposable SQL; test-principal cases are not live Entra sign-in |
| Database | Raw-write integrity, explicit transaction, lease-serialization methods in `ApiTests`; `MigrationSeedTests` | Fresh TRX required; no stale results or skipped/non-passing backend cases accepted |
| Component | `npm test` | Synthetic browser/API dependencies, not real SQL or browser rendering |
| End-to-end | Existing published-image runner and signature scenarios | Successful tested versions recorded separately |
| Authorization | `ApiTests.RoleMatrixEnforcesReadAndConfigurationBoundaries`, `LocalAuthTests`; four-role browser flows | Backend resource authorization remains authoritative |
| Accessibility | Existing browser assertions plus supplied human checklist | Automated assertions do not prove screen-reader behavior or full WCAG conformance |
| Post-deployment | Both new Preview and Release pulled-pair migrations/startup/browser checks | Disposable image deployment; live hosting remains separately authorized |

The runner's selectors are representative mappings into the **unfiltered**
backend suite, not a replacement test suite. Integrity, transaction, lease and
permission files contribute to the partial `ApiTests` class; their filenames
are not runtime class names. Every required selector must match executed,
passing cases in the fresh TRX. A command failure, stale/missing TRX, source
mismatch or missing version cannot produce an overall pass.

## Human keyboard and screen-reader checklist

Copy the [empty example](qa-02-manual-evidence.example.json) to a local,
ignored evidence location. A human must fill it after actual execution; do not
replace `pending` with `passed` merely to make the runner green. Record a
non-future execution timestamp with timezone, tested full Preview commit,
tester, browser/version, screen reader/version and synthetic environment.
Do not include credentials, cookies, tokens or real resident data.

Use Windows Narrator or an already approved screen reader. Sign in as each
synthetic role and use Tab, Shift+Tab, Enter, arrows and Escape:

| Checklist ID | Actual checks and notes to record |
|---|---|
| keyboard-navigation | Logical order, visible focus, menus/map controls and no keyboard traps |
| keyboard-dialogs | Initial focus, labels, Escape/close and focus restoration |
| screen-reader-navigation | Headings, landmarks, names, roles and states announced correctly |
| screen-reader-feedback | Validation errors, failed/empty states and status announcements understandable |
| scenario-a | Existing Aurora 4B leak scenario, resident report through staff processing and closure |
| scenario-b | Existing Aurora month-end scenario, statements and simulated payment |
| role-administrator | Allowed administrative navigation and applicable restricted actions |
| role-building-manager | Scoped building workflow and denied administration |
| role-resident | Own records/read-only map and denied staff/audit access |
| role-technician | Assigned work workflow and denied billing access |

Use the [signature suite](../../frontend/e2e/signature-scenarios.spec.ts) and
[role smoke guide](frontend-routing-smoke.md) for precise workflows. Each result
needs notes describing observations or linking sanitized evidence. Fix failures
and recheck affected flows. The runner validates completeness and source
matching of the supplied attestation; it cannot independently establish that a
human actually used assistive technology.
The JSON report retains the supplied attestation metadata and checklist.
Only include non-sensitive test evidence.

## Baseline and completion

Implementation starts on the user-selected QA branch at Preview
`3f5b8c7eb0c673d9e1300448ad39e7556d096342`; Main was checked at
`ff238f44d617d909114a0ce756c59c028f24e952`. Reuse FE-C11's suites and
OPS-C05's isolated smoke; do not import the cancelled Main hotfix or overlapping
BE-C01/DB-C06 work. No API, SQL schema/access pattern, data-model relationship,
normalization, runtime authority or deployment architecture changes.

Manual evidence and a verified new Release image pair were not available at
this baseline. The source-only v0.3.0 page is not image-smoke evidence. Keep
#217 open and out of Done until every criterion has appropriate evidence and
the engineer explicitly approves closure. A report, CI badge or PR merge alone
does not establish that acceptance.

The runner's own synthetic regression harness is
`.\scripts\Test-QA02.Tests.ps1`. Its fake Git/npm/Docker/SQL/manual results
exercise reporting failures only; they never qualify as QA-02 product or human
acceptance evidence. PR CI runs this harness in its existing Windows job.
