$ErrorActionPreference = 'Stop'
$scanner = Join-Path $PSScriptRoot 'Test-ImageSecrets.ps1'
$privateMarker = 'synthetic-sensitive-marker'
$report = ''
$scanExit = 0
$missingImage = $false
$scanCalls = 0
$passed = 0

function docker {
    if ($args[0] -eq 'info') {
        $global:LASTEXITCODE = 0
        return 'Rancher Desktop|synthetic'
    }
    if ($args[0] -eq 'image') {
        $global:LASTEXITCODE = if ($missingImage) { 1 } else { 0 }
        if (!$missingImage) { return 'sha256:synthetic-image' }
        return
    }
    if ($args[0] -ne 'run' -or $args -notcontains 'secret' -or
        $args -contains '--severity' -or $args -contains '--ignorefile' -or
        $args -notcontains '--image-src' -or $args -notcontains 'docker') {
        throw 'Secret scan must use local images without severity filters or suppression files.'
    }
    $script:scanCalls++
    $global:LASTEXITCODE = $scanExit
    return $report
}

$report = @{ SchemaVersion = 2; ArtifactName = 'synthetic-image'; Results = @() } | ConvertTo-Json
& $scanner -Image 'synthetic-image' 6>&1 | Out-Null
$passed++

foreach ($severity in @('UNKNOWN', 'LOW', 'MEDIUM', 'HIGH', 'CRITICAL')) {
    $report = @{
        SchemaVersion = 2; ArtifactName = 'synthetic-image'
        Results = @(@{ Secrets = @(@{ Severity = $severity; Match = $privateMarker }) })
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
    @{ Report = "invalid-json-$privateMarker"; Exit = 0 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"synthetic-image"}'; Exit = 0 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"synthetic-image","Results":"invalid"}'; Exit = 0 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"synthetic-image","Results":[null]}'; Exit = 0 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"synthetic-image","Results":[{"Secrets":null}]}'; Exit = 0 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"synthetic-image","Results":[{"Secrets":{}}]}'; Exit = 0 },
    @{ Report = '{"SchemaVersion":2,"ArtifactName":"synthetic-image","Results":[]}'; Exit = 1 },
    @{ Report = ''; Exit = 2 }
)) {
    $report = $case.Report
    $scanExit = $case.Exit
    $message = ''
    try { & $scanner -Image 'synthetic-image' 6>&1 | Out-Null }
    catch { $message = $_.Exception.Message }
    if (!$message -or $message.Contains($privateMarker)) { throw 'Scanner failure did not fail safely.' }
    $passed++
}
$missingImage = $true
$before = $scanCalls
$message = ''
try { & $scanner -Image 'missing-image' 6>&1 | Out-Null }
catch { $message = $_.Exception.Message }
if ($message -ne 'The secret scan requires an existing local image.' -or $scanCalls -ne $before) {
    throw 'Missing local image must stop before invoking the scanner.'
}
$passed++
$global:LASTEXITCODE = 0
Write-Host "PASS: $passed secret-gate cases; all severities block, scanner failures fail closed, and matches stay out of output."
