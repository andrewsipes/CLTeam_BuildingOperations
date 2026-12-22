param([Parameter(Mandatory)][string[]]$Image)

$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Assert-RancherEngine.ps1') -AllowCiEngine
$policy = Join-Path (Split-Path $PSScriptRoot -Parent) '.github/trivy-image-secrets.yaml'
if (!(Test-Path -LiteralPath $policy -PathType Leaf)) { throw 'The required image secret policy is missing.' }

function Get-ScanPython {
    $PSNativeCommandUseErrorActionPreference = $false
    foreach ($name in @('python3', 'python', 'py')) {
        $command = Get-Command $name -CommandType Application -ErrorAction SilentlyContinue |
            Select-Object -First 1
        if (!$command) { continue }
        $arguments = @()
        if ($name -eq 'py') { $arguments += '-3' }
        try {
            $version = & $command.Source @arguments -c 'import sys; print(sys.version_info.major)' 2>$null
        }
        catch [System.Management.Automation.ApplicationFailedException] { continue }
        if ($LASTEXITCODE -eq 0 -and $version -is [string] -and $version -ceq '3') {
            return @{ Path = $command.Source; Arguments = $arguments }
        }
    }
    throw 'The image secret gate requires a working Python 3 interpreter (python3, python, or py -3).'
}

$python = Get-ScanPython
$pythonArguments = $python.Arguments

function Assert-CleanScan([string]$ArtifactName, [string[]]$ScanArguments) {
    $json = & trivy image --skip-version-check --cache-backend memory --secret-config $policy `
        --format json --exit-code 1 @ScanArguments 2>$null
    $scanExit = $LASTEXITCODE
    if ($scanExit -notin @(0, 1)) { throw "Image secret scanner failed with exit code $scanExit." }
    if ([string]::IsNullOrWhiteSpace(($json -join "`n"))) {
        throw 'Image secret scanner returned empty output; no clean result is available.'
    }
    try { $report = $json | ConvertFrom-Json -ErrorAction Stop }
    catch [ArgumentException], [InvalidOperationException] {
        throw 'Image secret scanner returned invalid JSON; no clean result is available.'
    }
    if ($report -isnot [pscustomobject] -or $report.SchemaVersion -ne 2 -or
        $report.ArtifactName -isnot [string] -or $report.ArtifactName -cne $ArtifactName) {
        throw 'Image secret scanner returned an incomplete report; no clean result is available.'
    }
    $count = 0
    if ($report.PSObject.Properties.Name -contains 'Results') {
        if ($report.Results -isnot [array]) { throw 'Image secret scanner returned an invalid results list.' }
        foreach ($result in $report.Results) {
            if ($result -isnot [pscustomobject] -or $result.Target -isnot [string] -or
                [string]::IsNullOrWhiteSpace($result.Target)) {
                throw 'Image secret scanner returned an invalid result entry.'
            }
            if ($result.PSObject.Properties.Name -contains 'Secrets') {
                if ($result.Secrets -isnot [array]) { throw 'Image secret scanner returned an invalid findings list.' }
                $count += $result.Secrets.Count
            }
        }
    }
    if ($count -gt 0) {
        throw 'Image contains a possible secret. Block delivery and use the exposure-response runbook; matched values are not printed.'
    }
    if ($scanExit -ne 0) { throw 'Image secret scanner failed despite reporting no findings.' }
}

foreach ($target in $Image) {
    $imageId = & docker image inspect --format '{{.Id}}' $target
    if ($LASTEXITCODE -ne 0) { throw 'The secret scan requires an existing local image.' }
    # Keep caller configuration, suppressions, and cached analysis out of the gate.
    $trivyEnvironment = @(Get-ChildItem Env:TRIVY_*)
    $scanDirectory = [IO.Directory]::CreateTempSubdirectory('buildingops-image-scan-')
    Push-Location $scanDirectory.FullName
    try {
        foreach ($setting in $trivyEnvironment) {
            [Environment]::SetEnvironmentVariable($setting.Name, [NullString]::Value, 'Process')
        }
        Assert-CleanScan -ArtifactName $imageId -ScanArguments @(
            '--image-src', 'docker', '--scanners', 'secret', '--image-config-scanners', 'secret', $imageId
        )

        # Scan the original layers again without the base-layer skip, plus the
        # regular dependency files that Trivy 0.70 skips under node_modules.
        $layers = & docker image inspect --format '{{json .RootFS.Layers}}' $imageId 2>$null
        if ($LASTEXITCODE -ne 0 -or !$layers) { throw 'Could not identify the inspected image layers.' }
        & docker image save --output original.tar $imageId 2>$null | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not archive the inspected local image.' }
        & $python.Path @pythonArguments (Join-Path $PSScriptRoot 'prepare-secret-scan-archive.py') original.tar layers.tar $layers
        if ($LASTEXITCODE -ne 0) { throw 'Could not verify and prepare every image layer for scanning.' }
        Remove-Item -LiteralPath original.tar
        Assert-CleanScan -ArtifactName 'layers.tar' -ScanArguments @('--scanners', 'secret', '--input', 'layers.tar')
        Write-Host "Image $imageId secret findings (all severities, including inherited layers): 0"
    }
    finally {
        foreach ($setting in $trivyEnvironment) {
            [Environment]::SetEnvironmentVariable($setting.Name, $setting.Value, 'Process')
        }
        Pop-Location
        $scanDirectory.Delete($true)
    }
}
