#requires -Version 7.5
[CmdletBinding()]
param(
    [Parameter(Mandatory)][uri]$BaseUrl,
    [ValidatePattern('^building-operations-ci(?:-[a-z0-9-]+)?$')]
    [string]$ComposeProjectName,
    [ValidatePattern('^[a-zA-Z0-9-]+\.spec\.ts$')]
    [string]$ExcludeScenarioFile
)

$ErrorActionPreference = 'Stop'
if ($BaseUrl.Scheme -ne 'http' -or $BaseUrl.Host -ne 'localhost' -or $BaseUrl.AbsolutePath -ne '/' -or
    $BaseUrl.UserInfo -or $BaseUrl.Query -or $BaseUrl.Fragment) {
    throw 'Run signature scenarios against a disposable HTTP stack on localhost.'
}
foreach ($name in @('DEMO_PASSWORD', 'DEMO_REFERENCE_DATE')) {
    if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($name))) {
        throw "Supply $name from the disposable PX-08 seed configuration."
    }
}
$oldBaseUrl = $env:SIGNATURE_BASE_URL
$env:SIGNATURE_BASE_URL = $BaseUrl.GetLeftPart([UriPartial]::Authority)
Push-Location (Join-Path (Split-Path $PSScriptRoot -Parent) 'frontend')
try {
    if (-not $ComposeProjectName) {
        if ($ExcludeScenarioFile) { throw 'Scenario exclusion requires the explicitly named disposable CI project.' }
        & npm run test:e2e
        if ($LASTEXITCODE -ne 0) { throw "Browser signature scenarios failed ($LASTEXITCODE)." }
    }
    else {
        $listing = & npm run --silent test:e2e -- --list --reporter=json
        if ($LASTEXITCODE -ne 0) { throw 'Browser scenario discovery failed.' }
        $catalog = ($listing -join "`n") | ConvertFrom-Json
        function Get-ScenarioLocation($suites) {
            foreach ($suite in $suites) {
                foreach ($spec in $suite.specs) {
                    if ([IO.Path]::GetFileName($spec.file) -eq $ExcludeScenarioFile) { continue }
                    "$([regex]::Escape((Join-Path $catalog.config.rootDir $spec.file))):$($spec.line)"
                }
                Get-ScenarioLocation $suite.suites
            }
        }
        $locations = @(Get-ScenarioLocation $catalog.suites | Select-Object -Unique)
        if ($locations.Count -eq 0) { throw 'No browser scenarios were discovered.' }
        $backend = @(& docker compose --project-name $ComposeProjectName ps --all -q backend)
        if ($LASTEXITCODE -ne 0 -or $backend.Count -ne 1) {
            throw 'Expected exactly one backend in the explicitly named disposable CI project.'
        }
        $published = @(& docker compose --project-name $ComposeProjectName port frontend 8090)
        if ($LASTEXITCODE -ne 0 -or $published.Count -ne 1 -or
            $published[0] -notmatch "^(127\.0\.0\.1|0\.0\.0\.0|\[::\]):$($BaseUrl.Port)$") {
            throw 'The disposable frontend port must match BaseUrl.'
        }
        $failed = @()
        $index = 0
        foreach ($location in $locations) {
            $index++
            Write-Host "Isolated browser scenario $index/$($locations.Count): $location"
            & docker compose --project-name $ComposeProjectName restart --no-deps backend
            if ($LASTEXITCODE -ne 0) { throw 'Disposable backend restart failed.' }
            $deadline = [DateTimeOffset]::UtcNow.AddSeconds(90)
            do {
                $health = & docker inspect --format '{{.State.Health.Status}}' $backend[0]
                if ($LASTEXITCODE -ne 0) { throw 'Cannot inspect disposable backend readiness.' }
                if ($health -eq 'healthy') { break }
                if ([DateTimeOffset]::UtcNow -ge $deadline) { throw 'Disposable backend did not become healthy.' }
                Start-Sleep -Seconds 1
            } while ($true)
            & npm run test:e2e -- $location --output "../artifacts/playwright/scenario-$index"
            if ($LASTEXITCODE -ne 0) { $failed += $location }
        }
        if ($failed.Count -gt 0) { throw "Browser scenarios failed: $($failed -join ', ')" }
    }
}
finally {
    Pop-Location
    $env:SIGNATURE_BASE_URL = $oldBaseUrl
}
