$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'Test-QA02.ps1'
$example = Join-Path $PSScriptRoot '../docs/testing/qa-02-manual-evidence.example.json'
$fixture = [IO.Directory]::CreateTempSubdirectory('buildingops-qa02-test-').FullName
$revision = 'a' * 40
$state = @{}
$originalDirectory = (Get-Location).Path
function git {
    $global:LASTEXITCODE = 0
    switch ($args[0]) {
        'rev-parse' { return $revision }
        'status' { if ($state.mode -eq 'dirty') { return ' M synthetic.txt' }; return }
        'rev-list' { return $revision }
        default { throw "Unexpected Git probe: $($args[0])" }
    }
}
function npm {
    $global:LASTEXITCODE = if (($state.mode -eq 'component-failure' -and $args[0] -eq 'test') -or
        ($state.mode -eq 'server-failure' -and $args -contains 'test:server')) { 1 } else { 0 }
}
function docker {
    $global:LASTEXITCODE = 0
    if ($args[3] -like '*RepoDigests*') {
        return ('["{0}@sha256:{1}"]' -f ($args[-1] -replace ':v1\.0\.0$|:[a-f0-9]{40}$', ''), ('b' * 64))
    }
    return $(if ($state.mode -eq 'wrong-image-source') { 'c' * 40 } else { $revision })
}
try {
    [void][IO.Directory]::CreateDirectory((Join-Path $fixture 'scripts'))
    [void][IO.Directory]::CreateDirectory((Join-Path $fixture 'frontend'))
    Copy-Item -LiteralPath $source -Destination (Join-Path $fixture 'scripts/Test-QA02.ps1')
    @'
param([switch]$KeepResults)
if ($state.mode -eq 'stale-trx') { return }
$path = Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts/tests'
[void][IO.Directory]::CreateDirectory($path)
$tests = @('DomainTests.Rule','ApiTests.Request','ApiTests.IntegrityConstraintsRejectInvalidRawWrites',
    'MigrationSeedTests.Seed','ApiTests.SharedSaveOwnsAnExplicitTransactionOnlyWhenNeeded',
    'ApiTests.LeaseIntegritySerializesAnEmptyUnitAndRechecksAfterCommitOrRollback',
    'ApiTests.RoleMatrixEnforcesReadAndConfigurationBoundaries','LocalAuthTests.LocalLogin')
if ($state.mode -eq 'missing-representative') {
    $tests = $tests | Where-Object { $_ -ne 'ApiTests.RoleMatrixEnforcesReadAndConfigurationBoundaries' }
}
$definitions = ''
$results = ''
foreach ($test in $tests) {
    $class, $method = $test.Split('.')
    $definitions += "<UnitTest id='$test'><TestMethod className='Synthetic.$class' name='$method' /></UnitTest>"
    $outcome = if ($state.mode -eq 'skipped-test' -and $class -eq 'DomainTests') { 'NotExecuted' } else { 'Passed' }
    $results += "<UnitTestResult testId='$test' outcome='$outcome' />"
}
"<TestRun xmlns='http://microsoft.com/schemas/VisualStudio/TeamTest/2010'><TestDefinitions>$definitions</TestDefinitions><Results>$results</Results></TestRun>" |
    Set-Content -LiteralPath (Join-Path $path "$([guid]::NewGuid()).trx")
'@ | Set-Content -LiteralPath (Join-Path $fixture 'scripts/Test-Backend.ps1')
    @'
param([string]$ImagePrefix,[string]$Tag)
if ($state.mode -eq 'smoke-failure') { throw 'Synthetic registry/smoke failure.' }
if ($args -contains '-LocalImages') { throw 'Registry pull must not be bypassed.' }
$state.smokes++
'@ | Set-Content -LiteralPath (Join-Path $fixture 'scripts/Test-PublishedImages.ps1')
    foreach ($case in @('success', 'missing-evidence', 'stale-trx', 'missing-representative', 'skipped-test',
            'component-failure', 'server-failure', 'smoke-failure', 'wrong-image-source', 'stale-manual', 'incomplete-manual', 'timezone-less-manual', 'dirty')) {
        $state.mode = $case
        $state.smokes = 0
        $manual = Get-Content -LiteralPath $example -Raw | ConvertFrom-Json
        $manual.tester = 'Synthetic harness attestation, not a human verification'
        $manual.performedAt = '2026-01-01T00:00:00Z'
        if ($case -eq 'timezone-less-manual') { $manual.performedAt = '2026-01-01T00:00:00' }
        $manual.revision = if ($case -eq 'stale-manual') { 'd' * 40 } else { $revision }
        $manual.browser = 'Synthetic browser'
        $manual.screenReader = 'Synthetic screen reader'
        $manual.environment = 'Synthetic fixture only'
        foreach ($item in $manual.checks) { $item.status = 'passed'; $item.notes = 'Harness fixture, not acceptance evidence.' }
        if ($case -eq 'incomplete-manual') { $manual.checks[0].status = 'pending' }
        $manualPath = Join-Path $fixture 'manual.json'
        $manual | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manualPath
        $parameters = @{
            ImagePrefix = 'registry.invalid/synthetic'; PreviewCommit = $revision
            ReleaseVersion = 'v1.0.0'; ReleaseCommit = $revision; ManualEvidencePath = $manualPath
        }
        if ($case -eq 'missing-evidence') { $parameters = @{} }
        $before = @()
        if (Test-Path -LiteralPath (Join-Path $fixture 'artifacts/qa-02')) {
            $before = @(Get-ChildItem (Join-Path $fixture 'artifacts/qa-02') -Filter report.json -Recurse |
                Select-Object -ExpandProperty FullName)
        }
        $failure = $null
        try { & (Join-Path $fixture 'scripts/Test-QA02.ps1') @parameters }
        catch { $failure = $_ }
        $files = @(Get-ChildItem (Join-Path $fixture 'artifacts/qa-02') -Filter report.json -Recurse |
            Where-Object FullName -NotIn $before)
        if ($files.Count -ne 1) { throw "Missing or ambiguous report for $case`: $failure" }
        $report = Get-Content -LiteralPath $files[0].FullName -Raw | ConvertFrom-Json
        if ($case -eq 'success') {
            if ($failure -or $report.status -ne 'passed' -or $state.smokes -ne 2 -or
                $report.imageSmoke.release.digests.frontend -notmatch '@sha256:' -or
                $report.humanAttestation.revision -cne $revision) { throw "Passing flow failed: $failure" }
        }
        elseif (-not $failure -or $report.status -eq 'passed') { throw "Unsafe acceptance for $case." }
        if ($case -eq 'missing-evidence' -and ($report.status -ne 'pending' -or $state.smokes -ne 0)) {
            throw 'Missing evidence must remain pending without starting a deployment.'
        }
        if ($case -in @('stale-trx', 'missing-representative', 'skipped-test') -and $report.checks.authorization.status -ne 'failed') {
            throw 'Incomplete backend evidence was accepted.'
        }
        if ($case -eq 'server-failure' -and $report.checks.unit.status -ne 'failed') {
            throw 'A server test failure must fail the unit level.'
        }
        if ((Get-Location).Path -cne $originalDirectory) { throw 'Runner leaked its working directory.' }
    }
    Write-Host 'PASS: 13 QA-02 report cases; failures, stale/missing evidence, source matching and manual limits exercised with synthetic runners only.'
}
finally {
    Remove-Item -LiteralPath $fixture -Recurse -Force
}
