$ErrorActionPreference = 'Stop'
$scanner = Join-Path $PSScriptRoot 'Test-ImageSecrets.ps1'
$privateMarker = 'synthetic-sensitive-marker'
$report = ''
$scanExit = 0
$missingImage = $false
$scannerState = @{ ScanCalls = 0 }
$expectedImageId = 'sha256:synthetic-image'
$checkoutDirectory = $PWD.Path
$policy = Join-Path (Split-Path $PSScriptRoot -Parent) '.github/trivy-image-secrets.yaml'
$passed = 0

function docker {
    if ($args[0] -eq 'info') {
        $global:LASTEXITCODE = 0
        return 'Rancher Desktop|synthetic'
    }
    if ($args[0] -eq 'image' -and $args[1] -eq 'inspect') {
        $global:LASTEXITCODE = if ($missingImage) { 1 } else { 0 }
        if (!$missingImage) { return $expectedImageId }
        return
    }
    throw 'Only the local inspect operation is allowed.'
}

function trivy {
    $expected = "image --skip-version-check --image-src docker --cache-backend memory --secret-config $policy --scanners secret --image-config-scanners secret --format json --exit-code 1 $expectedImageId"
    if (($args -join ' ') -cne $expected -or $PWD.Path -eq $checkoutDirectory) {
        throw 'Secret scan must cover files/configuration on the local image ID without severity filters or suppressions.'
    }
    $scannerState.ScanCalls++
    if (Get-ChildItem Env:TRIVY_*) { throw 'The scan inherited Trivy settings from the caller.' }
    $global:LASTEXITCODE = $scanExit
    return $report
}

$report = @{ SchemaVersion = 2; ArtifactName = $expectedImageId; Results = @() } | ConvertTo-Json
& $scanner -Image 'synthetic-image' 6>&1 | Out-Null
$passed++
$report = @{ SchemaVersion = 2; ArtifactName = $expectedImageId } | ConvertTo-Json
& $scanner -Image 'synthetic-image' 6>&1 | Out-Null
$passed++

$filterSettings = @{
    TRIVY_SEVERITY = 'CRITICAL'
    TRIVY_IGNOREFILE = 'caller.ignore'
    TRIVY_SKIP_FILES = 'caller-pattern'
}
$previousSettings = @{}
$report = @{
    SchemaVersion = 2; ArtifactName = $expectedImageId
    Results = @(@{ Target = 'synthetic-target'; Secrets = @(@{ Severity = 'LOW' }) })
} | ConvertTo-Json -Depth 6
$scanExit = 1
try {
    foreach ($name in $filterSettings.Keys) {
        $previousSettings[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        [Environment]::SetEnvironmentVariable($name, $filterSettings[$name], 'Process')
    }
    $message = ''
    try { & $scanner -Image 'synthetic-image' 6>&1 | Out-Null }
    catch { $message = $_.Exception.Message }
    if ($message -notlike 'Image contains a possible secret.*') { throw 'Caller filters interfered with secret scanning.' }
    foreach ($name in $filterSettings.Keys) {
        if ([Environment]::GetEnvironmentVariable($name, 'Process') -cne $filterSettings[$name]) {
            throw 'The scan did not restore the caller filter after rejecting the image.'
        }
    }
    $passed++
}
finally {
    foreach ($name in $previousSettings.Keys) {
        $value = $previousSettings[$name]
        if ($null -eq $value) { [Environment]::SetEnvironmentVariable($name, [NullString]::Value, 'Process') }
        else { [Environment]::SetEnvironmentVariable($name, $value, 'Process') }
    }
}

foreach ($severity in @('UNKNOWN', 'LOW', 'MEDIUM', 'HIGH', 'CRITICAL')) {
    $report = @{
        SchemaVersion = 2; ArtifactName = $expectedImageId
        Results = @(@{ Target = 'synthetic-target'; Secrets = @(@{ Severity = $severity; Match = $privateMarker }) })
    } | ConvertTo-Json -Depth 6
    $scanExit = 1
    $output = [Collections.Generic.List[object]]::new()
    $message = ''
    try { & $scanner -Image 'synthetic-image' 6>&1 | ForEach-Object { $output.Add($_) } }
    catch { $message = $_.Exception.Message }
    if ($message -notlike 'Image contains a possible secret.*') { throw "The $severity finding did not block delivery." }
    if (($output -join "`n") -like "*$privateMarker*" -or $message.Contains($privateMarker)) {
        throw 'The scan exposed its matched value in diagnostics.'
    }
    $passed++
}

foreach ($case in @(
    @{ Report = '{"synthetic-sensitive-marker":1,"SYNTHETIC-SENSITIVE-MARKER":2}'; Exit = 0 },
    @{ Report = ''; Exit = 0 },
    @{ Report = ' '; Exit = 0 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"synthetic-image","Results":[{}]}'; Exit = 0 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"synthetic-image","Results":[{"Target":""}]}'; Exit = 0 },
    @{ Report = "invalid-json-$privateMarker"; Exit = 0 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"different-image"}'; Exit = 0 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"synthetic-image"}'; Exit = 1 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"synthetic-image","Results":"invalid"}'; Exit = 0 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"synthetic-image","Results":[null]}'; Exit = 0 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"synthetic-image","Results":[{"Target":"synthetic-target","Secrets":null}]}'; Exit = 0 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"synthetic-image","Results":[{"Target":"synthetic-target","Secrets":{}}]}'; Exit = 0 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"synthetic-image","Results":[]}'; Exit = 1 },
    @{ Report = ''; Exit = 2 }
)) {
    $report = $case.Report.Replace('synthetic-image', $expectedImageId)
    $scanExit = $case.Exit
    $message = ''
    try { & $scanner -Image 'synthetic-image' 6>&1 | Out-Null }
    catch { $message = $_.Exception.Message }
    if (!$message -or $message.Contains($privateMarker)) { throw 'Scanner failure did not fail safely.' }
    $passed++
}
$missingImage = $true
$before = $scannerState.ScanCalls
$message = ''
try { & $scanner -Image 'missing-image' 6>&1 | Out-Null }
catch { $message = $_.Exception.Message }
if ($message -ne 'The secret scan requires an existing local image.' -or $scannerState.ScanCalls -ne $before) {
    throw 'Missing local image must stop before invoking the scanner.'
}
$passed++
$global:LASTEXITCODE = 0
Write-Host "PASS: $passed secret-gate cases; all severities block, scanner failures fail closed, and matches stay out of output."
