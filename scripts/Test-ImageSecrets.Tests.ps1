$ErrorActionPreference = 'Stop'
$scanner = Join-Path $PSScriptRoot 'Test-ImageSecrets.ps1'
$privateMarker = 'synthetic-sensitive-marker'
$report = ''
$scanExit = 0
$missingImage = $false
$dockerState = @{ ScanCalls = 0 }
$expectedImageId = 'sha256:synthetic-image'
$expectedScanner = 'aquasec/trivy:0.70.0@sha256:be1190afcb28352bfddc4ddeb71470835d16462af68d310f9f4bca710961a41e'
$passed = 0

function docker {
    if ($args[0] -eq 'info') {
        $global:LASTEXITCODE = 0
        return 'Rancher Desktop|synthetic'
    }
    if ($args[0] -eq 'image') {
        $global:LASTEXITCODE = if ($missingImage) { 1 } else { 0 }
        if (!$missingImage) { return $expectedImageId }
        return
    }
    if ($args[0] -ne 'run' -or $args -notcontains 'secret' -or
        $args -contains '--severity' -or $args -contains '--ignorefile' -or
        $args -notcontains '--image-src' -or $args -notcontains 'docker' -or
        $args -notcontains '--image-config-scanners' -or $args -notcontains $expectedScanner -or
        $args[-1] -cne $expectedImageId) {
        throw 'Secret scan must cover files/configuration on the local image ID without severity filters or suppressions.'
    }
    $dockerState.ScanCalls++
    $global:LASTEXITCODE = $scanExit
    return $report
}

$report = @{ SchemaVersion = 2; ArtifactName = $expectedImageId; Results = @() } | ConvertTo-Json
& $scanner -Image 'synthetic-image' 6>&1 | Out-Null
$passed++
$report = @{ SchemaVersion = 2; ArtifactName = $expectedImageId } | ConvertTo-Json
& $scanner -Image 'synthetic-image' 6>&1 | Out-Null
$passed++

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
$before = $dockerState.ScanCalls
$message = ''
try { & $scanner -Image 'missing-image' 6>&1 | Out-Null }
catch { $message = $_.Exception.Message }
if ($message -ne 'The secret scan requires an existing local image.' -or $dockerState.ScanCalls -ne $before) {
    throw 'Missing local image must stop before invoking the scanner.'
}
$passed++
$global:LASTEXITCODE = 0
Write-Host "PASS: $passed secret-gate cases; all severities block, scanner failures fail closed, and matches stay out of output."
