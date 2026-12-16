#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'Deploy-AppServiceImages.ps1'
$prefix = 'clteambuildgoperationscontainerregistry.azurecr.io/building-operations'
$parameters = @{
    Subscription = '3c8ffff1-bc39-4306-830b-214aae68b00b'
    BuildId = '123-1'
    FrontendImage = "$prefix-frontend@sha256:$('b' * 64)"
    BackendImage = "$prefix-backend@sha256:$('c' * 64)"
}

function az {
    $global:LASTEXITCODE = 0
    $method = $args[2]
    $uri = $args[4]
    if ($method -eq 'get') {
        $state.Reads.Add($uri)
        if ($state.FailFrontendRead -and $uri -match '/cltteam-building-operations-web[/?]') {
            $global:LASTEXITCODE = 1
            return
        }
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
    throw 'The ref moved after admission; deployment must not check it again.'
}

function curl {
    $global:LASTEXITCODE = 0
    $state.Probes.Add($args[-1])
    Set-Content -LiteralPath $args[4] -Value $state.HealthBody
    if ($args[-1].EndsWith('/health/live')) {
        $backend = if ($state.OldBackend) { '122-1' } else { $parameters.BuildId }
        $frontend = if ($state.OldFrontend) { '122-1' } else { $parameters.BuildId }
        return "200 " + (@{ 'x-frontend-build' = @($frontend); 'x-backend-build' = @($backend) } | ConvertTo-Json -Compress)
    }
    '200'
}

function Start-Sleep {}

function Test-Preflight([switch]$FailFrontendRead) {
    $state = @{
        Images = @{}
        Reads = [Collections.Generic.List[string]]::new()
        Writes = [Collections.Generic.List[string]]::new()
        Probes = [Collections.Generic.List[string]]::new()
        FailFrontendRead = $FailFrontendRead
    }
    try {
        & $script @parameters -Ref refs/heads/preview -PreflightOnly
        if ($FailFrontendRead) { throw 'Expected an inaccessible target to block preflight.' }
    }
    catch {
        if (!$FailFrontendRead -or $_.Exception.Message -notlike '*Could not verify the current App Service container reference*') { throw }
    }
    if ($state.Reads.Count -ne 2 -or $state.Reads[0] -notlike '*/cltteam-building-operations-api/slots/staging/config/web?*' -or
        $state.Reads[1] -notlike '*/cltteam-building-operations-web/slots/staging/config/web?*' -or
        $state.Writes.Count -ne 0 -or $state.Probes.Count -ne 0) {
        throw 'Preflight must only read both target slot configurations.'
    }
}

function Test-Deployment([string]$Ref, [string]$Suffix, [string]$Failure, [switch]$OldFrontend, [switch]$OldBackend, [switch]$WrongDigest, [switch]$IgnorePatch, [switch]$Unhealthy) {
    $state = @{
        OldFrontend = $OldFrontend
        OldBackend = $OldBackend
        Images = @{}
        Reads = [Collections.Generic.List[string]]::new()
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
        $expectedWrites = if ($IgnorePatch) { 1 } elseif ($Unhealthy -or $OldFrontend -or $OldBackend) { 2 } else { 0 }
        if ($state.Writes.Count -ne $expectedWrites) { throw 'Unexpected writes on failed deployment.' }
        if ($OldFrontend -or $OldBackend) {
            if ($state.Probes.Where({ !$_.EndsWith('/health/live') }).Count) { throw 'Smoke must wait for both serving builds.' }
        }
        elseif (!$Unhealthy -and $state.Probes.Count) { throw 'Smoke must not run after an image or target failure.' }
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
        ($state.Probes -join ',') -cne "$origin/health/live,$origin/sign-in,$origin/health/ready") {
        throw "Unexpected deployment behavior for $Ref."
    }
}

$summary = $env:GITHUB_STEP_SUMMARY
try {
    $env:GITHUB_STEP_SUMMARY = ''
    Test-Preflight
    Test-Preflight -FailFrontendRead
    Test-Deployment 'refs/heads/preview' '-staging'
    Test-Deployment 'refs/tags/v0.3.0' ''
    Test-Deployment 'refs/heads/main' '' 'validated stable release tag'
    Test-Deployment 'refs/heads/preview' '' 'Hosted smoke failed' -OldFrontend
    Test-Deployment 'refs/heads/preview' '' 'Hosted smoke failed' -OldBackend
    Test-Deployment 'refs/heads/preview' '' 'verified backend registry digest' -WrongDigest
    Test-Deployment 'refs/heads/preview' '' 'Could not verify the backend update' -IgnorePatch
    Test-Deployment 'refs/heads/preview' '' 'Hosted smoke failed' -Unhealthy
}
finally {
    $env:GITHUB_STEP_SUMMARY = $summary
}
Write-Host 'App Service deployment tests passed.'
