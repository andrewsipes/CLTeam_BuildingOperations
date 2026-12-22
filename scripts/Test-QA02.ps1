#requires -Version 7.5
[CmdletBinding()]
param(
    [string]$ImagePrefix,
    [ValidatePattern('^[0-9a-f]{40}$')][string]$PreviewCommit,
    [ValidatePattern('^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$')][string]$ReleaseVersion,
    [ValidatePattern('^[0-9a-f]{40}$')][string]$ReleaseCommit,
    [string]$ManualEvidencePath
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    $revision = & git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Cannot identify the QA source revision.' }
    $dirty = & git status --porcelain
    if ($LASTEXITCODE -ne 0) { throw 'Cannot identify uncommitted QA source changes.' }
    $directory = Join-Path $root "artifacts/qa-02/$([DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ'))-$([guid]::NewGuid().ToString('N').Substring(0, 8))"
    [void][IO.Directory]::CreateDirectory($directory)
    $checks = [ordered]@{}
    $checks['source-identity'] = [ordered]@{
        status = if ($dirty) { 'pending' } else { 'passed' }
        detail = 'Acceptance requires a clean committed checkout; dirty runs are provisional.'
    }

    function Invoke-Check([string]$Name, [string]$Command, [scriptblock]$Action) {
        $result = [ordered]@{
            name = $Name
            command = $Command
            startedAt = [DateTimeOffset]::UtcNow.ToString('o')
            status = 'passed'
            detail = 'Command completed successfully.'
        }
        try { & $Action | Out-Host }
        catch {
            $result.status = 'failed'
            $result.detail = "$Name failed; inspect the command output. Exception type: $($_.Exception.GetType().Name)."
            if ($_.Exception -is [IO.InvalidDataException]) { $result.detail = "$Name failed: $($_.Exception.Message)" }
            Write-Warning $result.detail
        }
        $result.completedAt = [DateTimeOffset]::UtcNow.ToString('o')
        return [pscustomobject]$result
    }

    $before = @{}
    if (Test-Path -LiteralPath (Join-Path $root 'artifacts/tests')) {
        Get-ChildItem (Join-Path $root 'artifacts/tests') -Filter '*.trx' |
            ForEach-Object { $before[$_.FullName] = $_.LastWriteTimeUtc.Ticks }
    }
    $backend = Invoke-Check 'backend' '.\scripts\Test-Backend.ps1 -KeepResults' {
        & (Join-Path $PSScriptRoot 'Test-Backend.ps1') -KeepResults
    }
    $backendSelectors = @{
        unit = @('^DomainTests\.')
        'real-database-integration' = @('^ApiTests\.')
        database = @('^ApiTests\.IntegrityConstraintsRejectInvalidRawWrites$', '^MigrationSeedTests\.',
            '^ApiTests\.SharedSaveOwnsAnExplicitTransactionOnlyWhenNeeded$',
            '^ApiTests\.LeaseIntegritySerializesAnEmptyUnitAndRechecksAfterCommitOrRollback$')
        authorization = @('^ApiTests\.RoleMatrixEnforcesReadAndConfigurationBoundaries$', '^LocalAuthTests\.')
    }
    $counts = @{}
    foreach ($level in $backendSelectors.Keys) {
        $counts[$level] = 0
        $checks[$level] = [ordered]@{
            status = 'failed'; command = $backend.command; revision = $revision
            detail = $backend.detail; passedTests = 0
        }
    }
    if ($backend.status -eq 'passed') {
        $parsed = Invoke-Check 'backend-evidence' 'Read only new/updated TRX from this backend execution' {
            $files = @(Get-ChildItem (Join-Path $root 'artifacts/tests') -Filter '*.trx' |
                Where-Object { -not $before.ContainsKey($_.FullName) -or $before[$_.FullName] -ne $_.LastWriteTimeUtc.Ticks })
            if ($files.Count -ne 1) { throw [IO.InvalidDataException]::new('Expected exactly one fresh backend TRX; refusing stale or ambiguous evidence.') }
            [xml]$trx = Get-Content -LiteralPath $files[0].FullName -Raw
            $definitions = @{}
            foreach ($definition in $trx.SelectNodes("//*[local-name()='TestDefinitions']/*[local-name()='UnitTest']")) {
                $method = $definition.SelectSingleNode("*[local-name()='TestMethod']")
                $definitions[$definition.id] = "$(($method.className -split ',')[0].Split('.')[-1]).$($method.name)"
            }
            $results = @($trx.SelectNodes("//*[local-name()='Results']/*[local-name()='UnitTestResult']"))
            if ($results.Count -eq 0 -or @($results | Where-Object outcome -NE 'Passed').Count) {
                throw [IO.InvalidDataException]::new('Backend TRX is empty or contains failed/skipped/non-passing tests.')
            }
            foreach ($level in $backendSelectors.Keys) {
                foreach ($selector in $backendSelectors[$level]) {
                    $matched = @($results | Where-Object { $definitions[$_.testId] -cmatch $selector })
                    if ($matched.Count -eq 0) { throw [IO.InvalidDataException]::new("Required backend test selector did not execute: $selector") }
                    $counts[$level] += $matched.Count
                }
            }
        }
        foreach ($level in $backendSelectors.Keys) {
            $checks[$level].status = $parsed.status
            $checks[$level].detail = $parsed.detail
            $checks[$level].passedTests = $counts[$level]
        }
    }

    Push-Location (Join-Path $root 'frontend')
    try {
        $component = Invoke-Check 'component' 'From frontend: npm test' {
            & npm test
            if ($LASTEXITCODE -ne 0) { throw 'Component tests failed.' }
        }
        $server = Invoke-Check 'production-server' 'From frontend: npm run test:server' {
            & npm run test:server
            if ($LASTEXITCODE -ne 0) { throw 'Website/API proxy tests failed.' }
        }
    }
    finally { Pop-Location }
    $checks.component = $component
    if ($server.status -ne 'passed') { $checks.unit.status = 'failed' }
    $checks.unit.serverTests = $server

    $smoke = [ordered]@{}
    foreach ($target in @('preview', 'release')) {
        $tag = if ($target -eq 'preview') { $PreviewCommit } else { $ReleaseVersion }
        $commit = if ($target -eq 'preview') { $PreviewCommit } else { $ReleaseCommit }
        if (-not $ImagePrefix -or -not $tag -or -not $commit) {
            $smoke[$target] = [ordered]@{ status = 'pending'; detail = "Supply ImagePrefix and the $target tag/commit for a real registry-pull smoke test." }
            continue
        }
        $identity = [ordered]@{}
        $smoke[$target] = Invoke-Check "$target-image-smoke" ".\scripts\Test-PublishedImages.ps1 -ImagePrefix $ImagePrefix -Tag $tag" {
            if ($target -eq 'release') {
                $tagged = & git rev-parse "$ReleaseVersion^{commit}"
                if ($LASTEXITCODE -ne 0 -or $tagged -cne $commit) { throw [IO.InvalidDataException]::new('Release tag does not match the declared source.') }
                $main = @(& git rev-list --first-parent origin/main)
                if ($LASTEXITCODE -ne 0 -or $main -cnotcontains $commit) { throw [IO.InvalidDataException]::new('Release is not on refreshed Main first-parent history.') }
            }
            & (Join-Path $PSScriptRoot 'Test-PublishedImages.ps1') -ImagePrefix $ImagePrefix -Tag $tag
            foreach ($service in @('frontend', 'backend')) {
                $reference = "$ImagePrefix-$service`:$tag"
                $source = & docker image inspect --format '{{index .Config.Labels "org.opencontainers.image.revision"}}' $reference
                if ($LASTEXITCODE -ne 0 -or $source -cne $commit) { throw [IO.InvalidDataException]::new("Published $service revision does not match the declared source.") }
                $digests = & docker image inspect --format '{{json .RepoDigests}}' $reference
                if ($LASTEXITCODE -ne 0) { throw "Cannot inspect published $service digests." }
                $digest = @($digests | ConvertFrom-Json | Where-Object { $_ -clike "$ImagePrefix-$service@sha256:*" })
                if ($digest.Count -ne 1) { throw [IO.InvalidDataException]::new("Expected one registry digest for published $service.") }
                $identity[$service] = $digest[0]
            }
        }
        $smoke[$target] | Add-Member -NotePropertyName revision -NotePropertyValue $commit
        $smoke[$target] | Add-Member -NotePropertyName digests -NotePropertyValue $identity
    }
    $executed = @($smoke.Values | Where-Object status -EQ 'passed')
    foreach ($level in @('end-to-end', 'automated-accessibility')) {
        $checks[$level] = [ordered]@{
            status = if ($executed.Count) { 'passed' } else { 'pending' }
            detail = 'Existing published-image runner executes both signature scenarios, four-role smoke and accessibility assertions on disposable SQL. See each version result.'
        }
        if (-not $executed.Count -and @($smoke.Values | Where-Object status -EQ 'failed').Count) {
            $checks[$level].status = 'failed'
        }
    }
    $checks['post-deployment'] = [ordered]@{
        status = if (@($smoke.Values | Where-Object status -NE 'passed').Count) { 'pending' } else { 'passed' }
        detail = 'Both new Preview and Release versions require pulled-image migration/startup/browser smoke; this is not hosted rollout evidence.'
    }
    if (@($smoke.Values | Where-Object status -EQ 'failed').Count) { $checks['post-deployment'].status = 'failed' }

    $manual = [ordered]@{ status = 'pending'; detail = 'A human must execute and attest the keyboard/screen-reader checklist; automation cannot provide this evidence.' }
    $attestation = [ordered]@{}
    if ($ManualEvidencePath) {
        $manual = Invoke-Check 'manual-accessibility' 'Validate the supplied human attestation; do not infer human execution' {
            $record = Get-Content -LiteralPath $ManualEvidencePath -Raw | ConvertFrom-Json -DateKind String
            foreach ($field in @('tester', 'performedAt', 'revision', 'browser', 'screenReader', 'environment')) {
                if ([string]::IsNullOrWhiteSpace($record.$field)) { throw [IO.InvalidDataException]::new("Manual evidence is missing $field.") }
            }
            $when = [DateTimeOffset]::MinValue
            if ($record.performedAt -notmatch '(Z|[+-]\d{2}:\d{2})$' -or
                -not [DateTimeOffset]::TryParse($record.performedAt, [ref]$when) -or $when -gt [DateTimeOffset]::UtcNow) {
                throw [IO.InvalidDataException]::new('Manual evidence needs an actual, non-future execution time with timezone.')
            }
            if (-not $PreviewCommit -or $record.revision -cne $PreviewCommit) { throw [IO.InvalidDataException]::new('Manual evidence must identify the tested Preview commit.') }
            $required = @('keyboard-navigation', 'keyboard-dialogs', 'screen-reader-navigation', 'screen-reader-feedback',
                'scenario-a', 'scenario-b', 'role-administrator', 'role-building-manager', 'role-resident', 'role-technician')
            if (@($record.checks).Count -ne $required.Count) { throw [IO.InvalidDataException]::new('Manual evidence needs exactly the ten checklist results.') }
            foreach ($id in $required) {
                $item = @($record.checks | Where-Object id -CEQ $id)
                if ($item.Count -ne 1 -or $item[0].status -cne 'passed' -or [string]::IsNullOrWhiteSpace($item[0].notes)) {
                    throw [IO.InvalidDataException]::new("Manual check $id needs one passing, described human result.")
                }
            }
            foreach ($field in @('tester', 'performedAt', 'revision', 'browser', 'screenReader', 'environment', 'checks')) {
                $attestation[$field] = $record.$field
            }
        }
        $manual.detail = "$($manual.detail) Supplied human attestation only; assistive-technology execution is not independently verified by this script."
    }
    $checks['manual-accessibility'] = $manual
    $status = if (@($checks.Values | Where-Object status -EQ 'failed').Count) { 'failed' }
        elseif (@($checks.Values | Where-Object status -NE 'passed').Count) { 'pending' } else { 'passed' }
    $report = [ordered]@{
        schemaVersion = 1; requirement = 'QA-02'; sourceRevision = $revision
        worktreeDirty = [bool]$dirty; completedAt = [DateTimeOffset]::UtcNow.ToString('o')
        status = $status; checks = $checks; imageSmoke = $smoke; humanAttestation = $attestation
    }
    $json = Join-Path $directory 'report.json'
    $report | ConvertTo-Json -Depth 15 | Set-Content -LiteralPath $json -Encoding utf8
    $lines = @('# QA-02 verification', '', "Source: ``$revision``; uncommitted changes: $([bool]$dirty).",
        "Overall: **$status**.", '', '| Required evidence | Status |', '|---|---|')
    foreach ($level in $checks.Keys) { $lines += "| $level | $($checks[$level].status) |" }
    foreach ($target in $smoke.Keys) { $lines += "| $target published-image smoke | $($smoke[$target].status) |" }
    $lines += @('', 'See report.json for commands, source revisions, digests and evidence limits.',
        'Human accessibility results are supplied attestations, not independently verified by this runner.',
        'A passing report does not authorize deployment, certify all legacy coverage or close QA-02.')
    $lines | Set-Content -LiteralPath (Join-Path $directory 'report.md') -Encoding utf8
    Write-Host "QA-02 $status. Evidence: $json"
    if ($status -ne 'passed') { throw "QA-02 is $status; required evidence is missing or failed. See $json" }
}
finally { Pop-Location }
