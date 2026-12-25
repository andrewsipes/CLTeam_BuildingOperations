$ErrorActionPreference = 'Stop'
$runner = Join-Path $PSScriptRoot 'Test-SignatureScenarios.ps1'
$original = @{}
foreach ($name in @('DEMO_PASSWORD', 'DEMO_REFERENCE_DATE', 'SIGNATURE_BASE_URL')) {
    $original[$name] = [Environment]::GetEnvironmentVariable($name)
}
$startingDirectory = Get-Location
$state = @{}
function npm {
    $global:LASTEXITCODE = 0
    if ($args -contains '--list') {
        $extra = if ($state.mode -eq 'exclude-billing') {
            @(@{ file = 'billing-prerequisites.spec.ts'; line = 30 })
        } else { @() }
        return (@{
            config = @{ rootDir = (Join-Path $PSScriptRoot '..\frontend\e2e') }
            suites = @(@{
                specs = @(@{ file = 'one[map].spec.ts'; line = 10 }) + $extra
                suites = @(@{ specs = @(@{ file = 'two.spec.ts'; line = 20 }) })
            })
        } | ConvertTo-Json -Depth 10 -Compress)
    }
    if ($state.restarts -ne $state.outputs.Count + 1) { throw 'Scenario ran without a fresh backend.' }
    $file = if ($state.outputs.Count -eq 0) { 'one[map].spec.ts' } else { 'two.spec.ts' }
    $expectedPath = Join-Path $PSScriptRoot "..\frontend\e2e\$file"
    if ($args[2] -notmatch '^(.+):(\d+)$' -or
        $expectedPath -notmatch $Matches[1]) { throw 'Scenario selector did not match its literal file path.' }
    $state.outputs.Add($args[-1])
    if ($state.mode -eq 'scenario-failure' -and $state.outputs.Count -eq 1) { $global:LASTEXITCODE = 1 }
}
function docker {
    $global:LASTEXITCODE = 0
    if ($args[0] -eq 'inspect') { return 'healthy' }
    if ($args -contains 'ps') { return 'synthetic-backend' }
    if ($args -contains 'port') {
        if ($state.mode -eq 'wrong-port') { return '127.0.0.1:8090' }
        return '127.0.0.1:18990'
    }
    if ($args -contains 'restart') {
        if ($args -notcontains '--no-deps') { throw 'Dependencies must not restart.' }
        $state.restarts++
        if ($state.mode -eq 'restart-failure') { $global:LASTEXITCODE = 1 }
        return
    }
    throw "Unexpected Docker command: $args"
}
try {
    $env:DEMO_PASSWORD = [guid]::NewGuid().ToString('N')
    $env:DEMO_REFERENCE_DATE = '2026-12-16'
    $env:SIGNATURE_BASE_URL = 'original-test-origin'
    foreach ($case in @('success', 'exclude-billing', 'scenario-failure', 'restart-failure', 'wrong-port', 'protected-project')) {
        $state.mode = $case
        $state.restarts = 0
        $state.outputs = [System.Collections.Generic.List[string]]::new()
        $project = if ($case -eq 'protected-project') { 'clteam-building-operations' } else { 'building-operations-ci-harness' }
        $failure = $null
        $selection = if ($case -eq 'exclude-billing') { @{ ExcludeScenarioFile = 'billing-prerequisites.spec.ts' } } else { @{} }
        try { & $runner -BaseUrl http://localhost:18990 -ComposeProjectName $project @selection }
        catch { $failure = $_ }
        if (($case -in @('success', 'exclude-billing')) -eq ($null -ne $failure)) { throw "Unexpected result for $case`: $failure" }
        if ($case -in @('success', 'exclude-billing', 'scenario-failure')) {
            if ($state.restarts -ne 2 -or $state.outputs.Count -ne 2 -or
                $state.outputs[0] -eq $state.outputs[1]) { throw 'Scenarios/evidence were not isolated.' }
            if ($case -eq 'scenario-failure' -and $failure -notmatch 'Browser scenarios failed:') { throw $failure }
        }
        elseif ($case -eq 'restart-failure') {
            if ($state.restarts -ne 1 -or $state.outputs.Count -ne 0 -or
                $failure -notmatch 'Disposable backend restart failed.') { throw 'Restart failure did not stop browser execution.' }
        }
        elseif ($state.restarts -ne 0) { throw 'Unsafe fixture was restarted.' }
        if ($env:SIGNATURE_BASE_URL -ne 'original-test-origin' -or
            (Get-Location).Path -ne $startingDirectory.Path) { throw 'Runner leaked environment or working directory.' }
    }
    Write-Host 'PASS: scenario isolation, failure propagation, evidence retention and disposable-project guards.'
}
finally {
    foreach ($name in $original.Keys) { [Environment]::SetEnvironmentVariable($name, $original[$name]) }
}
