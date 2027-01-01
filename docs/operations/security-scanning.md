# Security scans and release exceptions

This policy covers [OPS-C07 (#122)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/122),
[SEC-09 (#213)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/213)
and [SEC-08 (#212)](https://github.com/andrewsipes/CLTeam_BuildingOperations/issues/212).

## What runs and where to find evidence

- [PR CI](../../.github/workflows/ci.yml) scans locked npm dependencies
  (including development dependencies) with Trivy and API dependencies
  with NuGet audit. It also runs ESLint, .NET analyzers, and Trivy image
  scans for the web and API images. Look in the frontend, API, and Compose
  jobs for the results.
- [Image publishing](../../.github/workflows/publish-images.yml) scans
  both app images before uploading them to the publish job. The run's
  `image-scans-<commit SHA>` artifact retains the vulnerability results for
  both images, including suppressed vulnerabilities when present. It does
  not include raw secret findings. A successful run records the verified
  ACR digests in its summary. Link the run and record those digests as
  evidence for the exact images tested.
- Both workflows additionally run the
  [all-severity image-secret gate](../../scripts/Test-ImageSecrets.ps1).
  It reuses the same pinned `setup-trivy` installer and Trivy CLI version
  as the vulnerability scans, without a scanner container or socket mount.
  It requires zero detected secrets, uses existing local images only, and prints
  image IDs and finding counts rather than matched values. Secret findings
  cannot be excused by the High/Critical vulnerability threshold or vulnerability
  suppression files. Invalid/incomplete scanner output fails, not passes.
  Filesystem and image-configuration secret detection are both enabled. The
  subsequent Trivy steps are vulnerability-only, so a failed secret gate cannot
  be followed by a duplicate table/JSON secret report leaking matched context.
  The gate ignores inherited `TRIVY_*` settings (restoring them after each
  scan) and uses an in-memory cache and a dedicated
  [secret policy](../../.github/trivy-image-secrets.yaml) that disables the
  built-in `tests`, `markdown`, `examples`, `vendor`, `locale-dir`, and
  `usr-dirs` exemptions.
  The original image/configuration scan is supplemented by a scan of a private
  local archive with the same ordered layers but without the history hints
  that cause Trivy 0.70.0 to skip inherited layers. The archive's layer IDs
  must match the inspected image, both scans must succeed, and the archive
  is deleted, never exported as evidence or published. The scan-only archive
  also adds copies of regular `node_modules` files at synthetic paths because
  the pinned analyzer skips that directory even with a custom policy. The
  original layer bytes stay intact and the synthetic layer never ships.
  Secret detection remains pattern-based; other built-in rules still apply.
  The [build-context regression](../../scripts/Test-SecretBuildContexts.ps1)
  verifies root/nested exclusions and real scanner fixtures for shipped test,
  Markdown, example, vendor, locale, system library and `node_modules` paths
  plus a marker in an inherited layer, without using real credentials.
  CI also tests archive binding and the Python 3 interpreter fallback.
  Use the [exposure-response/rotation runbook](secret-rotation.md) for a finding;
  scanners do not revoke leaked credentials.
- Release publication applies that gate to the exact pair built from the
  `main` tag and also requires the dependency scans and static checks in PR
  CI to pass on that tagged commit. Retain the scan results and image digests
  in the release record. Do not treat an earlier Preview scan as proof for a
  new image build.

## Triage and exceptions

An unresolved High or Critical finding blocks release unless a documented,
approved exception applies. The container gate includes unfixed findings;
the absence of an upstream patch is not an exception. Scanner or database
failures are failures, not clean results.

1. Record the finding ID, severity, installed version, affected package and
   scan target or image digest on the work item. Update the package or base
   image, or remove the affected dependency, when feasible. Scan again.
2. If no safe fix is available, record the impact, compensating controls,
   owner, expiration, and remediation plan. Obtain explicit risk acceptance
   from the repository owner before suppressing the finding. Do not add a
   suppression based solely on a green build or an available workaround.
3. Keep the suppression specific to the approved finding and target. The
   native Trivy YAML files are separate for the [npm lockfile](../../.github/trivyignore-npm.yaml),
   [frontend image](../../.github/trivyignore-frontend-image.yaml), and
   [API image](../../.github/trivyignore-backend-image.yaml). Require a Trivy
   `expired_at` date and include a reference to the approved exception in the
   statement. Use Trivy's target/package selectors where applicable; if the
   tool cannot scope the suppression as approved, leave the gate blocking.
   For NuGet, use an advisory-specific suppression only with the same
   documented approval; do not weaken audit severity or failure settings.
4. Record the approval and expiry below, link the PR, and recheck the scope on
   every release. Remove the suppression when the package is fixed, scope
   changes, or the exception expires. Expired exceptions are not approvals.

### Exception log

No active exceptions at this baseline. Keep a row per approved exception:

| Finding and affected target/version | Approval and rationale | Owner | Expires (UTC) | Remediation / status |
| --- | --- | --- | --- | --- |

## PX-03 Git-history false-positive scope (2027-01-01)

PR [#381](https://github.com/andrewsipes/CLTeam_BuildingOperations/pull/381)
uses the existing pinned Gitleaks 8.30.1 Git-history gate. Its
[configuration](../../.gitleaks.toml) extends all default rules and adds one
`generic-api-key` allowlist with `condition = "AND"`: the secret must match
`^px03-synthetic-csrf$` and the path must match exactly
`frontend/e2e/data-view-states.spec.ts`. This value is an intercepted browser
fixture's noncredential response, not a backend-issued antiforgery token.
Changing the current fixture alone would leave the historical findings.

Ryan explicitly authorized this exact scope in the PR follow-up on
2027-01-01: "I authorize the ws@8.23.4 and js-yaml@4.3.3 overrides, and a
Gitleaks exception limited to px03-synthetic-csrf in data-view-states.spec.ts,
preserving all default rules." Earlier execution-policy denials remain
historical evidence; the renewed request permitted the configuration edit.
This approval does not accept real credential exposure, authorize broader
exemptions, or waive human review.

The agent used the same pinned scanner image as CI against disposable
synthetic controls. Defaults detected all three controls; the scoped policy
retained two findings: a different marker in the approved file and the approved
marker in another file. A separate full-history run on source `9e457ad`
with this configuration exited 0 with zero findings. Only counts and safe
finding locations were displayed, not matched values or full scan logs.
These are local results; CI on the published correction must be checked
separately.

No scanner version, history range, failure setting, vulnerability exception,
image-secret rule or runtime antiforgery behavior changes. The maintainer must
recheck this exact scope when the fixture or scanner changes and before
release; remove it when the history scan no longer needs it. Unlike a timed
vulnerability risk acceptance, this record classifies a fixed synthetic
literal and does not grant an exemption to a live credential.

## Run the image gate locally

With Trivy 0.70.0, Python 3 (standard library only; `python3`, `python`, or
`py -3` on Windows), and both built or pulled images available locally on
the approved Docker engine, run from
the repository root (PowerShell examples; replace the image names if needed):

```powershell
.\scripts\Test-ImageSecrets.ps1 -Image @('building-operations-ci-frontend', 'building-operations-ci-backend')
trivy image --scanners vuln --pkg-types os,library --severity HIGH,CRITICAL --ignore-unfixed=false --exit-code 1 --show-suppressed --ignorefile .github/trivyignore-frontend-image.yaml building-operations-ci-frontend
trivy image --scanners vuln --pkg-types os,library --severity HIGH,CRITICAL --ignore-unfixed=false --exit-code 1 --show-suppressed --ignorefile .github/trivyignore-backend-image.yaml building-operations-ci-backend
```
