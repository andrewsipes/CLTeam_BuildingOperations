param([Parameter(Mandatory)][string[]]$Image)

$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Assert-RancherEngine.ps1') -AllowCiEngine
$policy = Join-Path (Split-Path $PSScriptRoot -Parent) '.github/trivy-image-secrets.yaml'
if (!(Test-Path -LiteralPath $policy -PathType Leaf)) { throw 'The required image secret policy is missing.' }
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
        $json = & trivy image --skip-version-check --image-src docker `
            --cache-backend memory --secret-config $policy `
            --scanners secret --image-config-scanners secret --format json --exit-code 1 $imageId 2>$null
        $scanExit = $LASTEXITCODE
    }
    finally {
        foreach ($setting in $trivyEnvironment) {
            [Environment]::SetEnvironmentVariable($setting.Name, $setting.Value, 'Process')
        }
        Pop-Location
        $scanDirectory.Delete()
    }
    if ($scanExit -notin @(0, 1)) { throw "Image secret scanner failed with exit code $scanExit." }
    if ([string]::IsNullOrWhiteSpace(($json -join "`n"))) {
        throw 'Image secret scanner returned empty output; no clean result is available.'
    }
    try { $report = $json | ConvertFrom-Json -ErrorAction Stop }
    catch [ArgumentException], [InvalidOperationException] {
        throw 'Image secret scanner returned invalid JSON; no clean result is available.'
    }
    if ($report -isnot [pscustomobject] -or $report.SchemaVersion -ne 2 -or
        $report.ArtifactName -isnot [string] -or $report.ArtifactName -cne $imageId) {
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
    Write-Host "Image $imageId secret findings (all severities): $count"
    if ($count -gt 0) {
        throw 'Image contains a possible secret. Block delivery and use the exposure-response runbook; matched values are not printed.'
    }
    if ($scanExit -ne 0) { throw 'Image secret scanner failed despite reporting no findings.' }
}
