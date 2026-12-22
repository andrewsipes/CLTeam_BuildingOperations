$ErrorActionPreference = 'Stop'
$scanner = Join-Path $PSScriptRoot 'Test-ImageSecrets.ps1'
$privateMarker = 'synthetic-sensitive-marker'
$report = ''
$scanExit = 0
$missingImage = $false
$scannerState = @{ ScanCalls = 0; SaveCalls = 0; PreparedBy = '' }
$workingPython = 'python3'
$saveExit = 0
$prepareExit = 0
$archiveReport = @{ SchemaVersion = 2; ArtifactName = 'layers.tar' } | ConvertTo-Json
$archiveScanExit = 0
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
        if (!$missingImage) {
            if ($args[3] -eq '{{json .RootFS.Layers}}') { return '[]' }
            return $expectedImageId
        }
        return
    }
    if (($args -join ' ') -ceq "image save --output original.tar $expectedImageId") {
        $scannerState.SaveCalls++
        $global:LASTEXITCODE = $saveExit
        if (!$saveExit) { [IO.File]::WriteAllText((Join-Path $PWD 'original.tar'), 'synthetic') }
        return
    }
    throw 'Only local image inspect and save operations are allowed.'
}

function Get-Command {
    param([string]$Name, $CommandType)
    if ($Name -in @('python3', 'python', 'py') -and $CommandType -eq 'Application') {
        if ($Name -cne 'python' -or $workingPython -ceq 'python') { @{ Source = $Name } }
    } else {
        Microsoft.PowerShell.Core\Get-Command @PSBoundParameters
    }
}

function Invoke-PythonFixture([string]$Name, [object[]]$Arguments) {
    if ($Name -ceq 'py') {
        if ($Arguments[0] -cne '-3') { throw 'Windows launcher must specify Python 3.' }
        $Arguments = $Arguments[1..($Arguments.Length - 1)]
    }
    if ($Arguments[0] -ceq '-c') {
        if ($Name -ceq 'python3' -and $workingPython -ceq 'py') {
            throw [System.Management.Automation.ApplicationFailedException]::new('Synthetic launcher failure.')
        }
        $global:LASTEXITCODE = 0
        if ($Name -ceq $workingPython) { return '3' }
        if ($workingPython -ceq 'unavailable') { return '2' }
        return
    }
    if ($Name -cne $workingPython -or $Arguments[1] -cne 'original.tar' -or
        $Arguments[2] -cne 'layers.tar' -or $Arguments[3] -cne '[]') {
        throw 'The scan archive must be bound to the inspected image layers.'
    }
    $scannerState.PreparedBy = $Name
    $global:LASTEXITCODE = $prepareExit
}

function python3 { Invoke-PythonFixture 'python3' $args }
function python { Invoke-PythonFixture 'python' $args }
function py { Invoke-PythonFixture 'py' $args }

function trivy {
    $expected = "image --skip-version-check --cache-backend memory --secret-config $policy --format json --exit-code 1"
    if ($PWD.Path -eq $checkoutDirectory) { throw 'The scan inherited the checkout directory.' }
    $scannerState.ScanCalls++
    if (Get-ChildItem Env:TRIVY_*) { throw 'The scan inherited Trivy settings from the caller.' }
    switch -CaseSensitive ($args -join ' ') {
        "$expected --image-src docker --scanners secret --image-config-scanners secret $expectedImageId" {
            $global:LASTEXITCODE = $scanExit
            return $report
        }
        "$expected --scanners secret --input layers.tar" {
            $global:LASTEXITCODE = $archiveScanExit
            return $archiveReport
        }
        default { throw 'Secret scan must use the exact local image and dedicated scan archive.' }
    }
}

$report = @{ SchemaVersion = 2; ArtifactName = $expectedImageId; Results = @() } | ConvertTo-Json
foreach ($workingPython in @('python3', 'python', 'py')) {
    $scannerState.PreparedBy = ''
    & $scanner -Image 'synthetic-image' 6>&1 | Out-Null
    if ($scannerState.PreparedBy -cne $workingPython) { throw 'Wrong Python 3 interpreter selected.' }
    $passed++
}
$workingPython = 'unavailable'
$before = $scannerState.ScanCalls
$savesBefore = $scannerState.SaveCalls
$message = ''
try { & $scanner -Image 'synthetic-image' 6>&1 | Out-Null }
catch { $message = $_.Exception.Message }
if ($message -notlike '*requires a working Python 3 interpreter*' -or
    $scannerState.ScanCalls -ne $before -or $scannerState.SaveCalls -ne $savesBefore) {
    throw 'Missing Python 3 did not stop the gate before scanning or saving the image.'
}
$passed++
$workingPython = 'python3'
$report = @{ SchemaVersion = 2; ArtifactName = $expectedImageId } | ConvertTo-Json
& $scanner -Image 'synthetic-image' 6>&1 | Out-Null
$passed++
$archiveReport = @{
    SchemaVersion = 2; ArtifactName = 'layers.tar'
    Results = @(@{ Target = 'synthetic-layer-file'; Secrets = @(@{ Match = $privateMarker }) })
} | ConvertTo-Json -Depth 6
$archiveScanExit = 1
$message = ''
try { & $scanner -Image 'synthetic-image' 6>&1 | Out-Null }
catch { $message = $_.Exception.Message }
if ($message -notlike 'Image contains a possible secret.*' -or $message.Contains($privateMarker)) {
    throw 'An inherited-layer finding did not safely block delivery.'
}
$passed++
$archiveReport = @{ SchemaVersion = 2; ArtifactName = 'layers.tar' } | ConvertTo-Json
$archiveScanExit = 0
foreach ($stage in @('save', 'prepare')) {
    $saveExit = if ($stage -eq 'save') { 1 } else { 0 }
    $prepareExit = if ($stage -eq 'prepare') { 1 } else { 0 }
    $before = $scannerState.ScanCalls
    $message = ''
    try { & $scanner -Image 'synthetic-image' 6>&1 | Out-Null }
    catch { $message = $_.Exception.Message }
    if ($message -notlike 'Could not *' -or $scannerState.ScanCalls -ne ($before + 1)) {
        throw "Archive $stage failure did not stop the gate before scanning the archive."
    }
    $passed++
}
$saveExit = $prepareExit = 0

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
