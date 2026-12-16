#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'Deploy-AppServiceImages.ps1'
$prefix = 'clteambuildgoperationscontainerregistry.azurecr.io/building-operations'
$parameters = @{
    Subscription = '3c8ffff1-bc39-4306-830b-214aae68b00b'
    SourceCommit = 'a' * 40
    FrontendImage = "$prefix-frontend@sha256:$('b' * 64)"
    BackendImage = "$prefix-backend@sha256:$('c' * 64)"
}

function az {
    $global:LASTEXITCODE = 0
    $method = $args[2]
    $uri = $args[4]
    if ($method -eq 'get') {
        if ($state.Images.ContainsKey($uri)) { return $state.Images[$uri] }
        return "DOCKER|$prefix-placeholder:old"
    }
    if ($method -ne 'patch') { throw "Unexpected ARM method: $method" }
    $body = Get-Content -Raw -LiteralPath $args[6].Substring(1) | ConvertFrom-Json -AsHashtable
    if ($body.Count -ne 1 -or $body.properties.Count -ne 1 -or !$body.properties.linuxFxVersion) {
        throw 'Deployment modified more than the container reference.'
    }
    $state.Writes.Add($uri)
    if (!$state.IgnorePatch) { $state.Images[$uri] = $body.properties.linuxFxVersion }
}

function git {
    $global:LASTEXITCODE = 0
    "$($state.Head)`trefs/heads/preview"
}

function curl {
    $global:LASTEXITCODE = 0
    $state.Probes.Add($args[-1])
    Set-Content -LiteralPath $args[4] -Value $state.HealthBody
    '200'
}

function Start-Sleep {}

function Test-Deployment([string]$Ref, [string]$Suffix, [string]$Failure, [switch]$Stale, [switch]$WrongDigest, [switch]$IgnorePatch, [switch]$Unhealthy) {
    $state = @{
        Head = if ($Stale) { 'd' * 40 } else { $parameters.SourceCommit }
        Images = @{}
        Writes = [Collections.Generic.List[string]]::new()
        Probes = [Collections.Generic.List[string]]::new()
        IgnorePatch = $IgnorePatch
        HealthBody = if ($Unhealthy) { 'Unhealthy' } else { 'Healthy' }
    }
    $inputParams = $parameters.Clone()
    if ($WrongDigest) { $inputParams.BackendImage = $parameters.FrontendImage }
    if ($Failure) {
        try {
            & $script @inputParams -Ref $Ref
            throw 'Expected deployment to fail.'
        }
        catch {
            if ($_.Exception.Message -notlike "*$Failure*") { throw }
        }
        $expectedWrites = if ($IgnorePatch) { 1 } elseif ($Unhealthy) { 2 } else { 0 }
        if ($state.Writes.Count -ne $expectedWrites) { throw 'Unexpected writes on failed deployment.' }
        if (!$Unhealthy -and $state.Probes.Count) { throw 'Smoke must not run after an image or target failure.' }
        return
    }
    & $script @inputParams -Ref $Ref
    $slot = if ($Suffix) { '/slots/staging' } else { '' }
    $base = "https://management.azure.com/subscriptions/$($parameters.Subscription)/resourceGroups/CLTeam_BuildingOperations-rg/providers/Microsoft.Web/sites"
    $origin = "https://cltteam-building-operations-web$Suffix.azurewebsites.net"
    if ($state.Writes.Count -ne 2 -or
        $state.Writes[0] -cne "$base/cltteam-building-operations-api$slot/config/web?api-version=2024-11-01" -or
        $state.Writes[1] -cne "$base/cltteam-building-operations-web$slot/config/web?api-version=2024-11-01" -or
        $state.Images[$state.Writes[0]] -cne "DOCKER|$($parameters.BackendImage)" -or
        $state.Images[$state.Writes[1]] -cne "DOCKER|$($parameters.FrontendImage)" -or
        ($state.Probes -join ',') -cne "$origin/sign-in,$origin/health/live,$origin/health/ready") {
        throw "Unexpected deployment behavior for $Ref."
    }
}

$summary = $env:GITHUB_STEP_SUMMARY
try {
    $env:GITHUB_STEP_SUMMARY = ''
    Test-Deployment 'refs/heads/preview' '-staging'
    Test-Deployment 'refs/tags/v0.3.0' ''
    Test-Deployment 'refs/heads/main' '' 'validated stable release tag'
    Test-Deployment 'refs/heads/preview' '' 'current Preview head' -Stale
    Test-Deployment 'refs/heads/preview' '' 'verified backend registry digest' -WrongDigest
    Test-Deployment 'refs/heads/preview' '' 'Could not verify the backend update' -IgnorePatch
    Test-Deployment 'refs/heads/preview' '' 'Hosted smoke failed' -Unhealthy
}
finally {
    $env:GITHUB_STEP_SUMMARY = $summary
}
Write-Host 'App Service deployment tests passed.'
