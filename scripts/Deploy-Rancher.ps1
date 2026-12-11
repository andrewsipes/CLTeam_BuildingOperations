#requires -Version 7.5
[CmdletBinding()]
param(
    [switch]$Bootstrap,
    [switch]$EnsureLocalAdmin,
    [switch]$Seed,
    [ValidatePattern('^[a-z0-9][a-z0-9_-]*$')]
    [string]$ProjectName = 'clteam-building-operations',
    [switch]$OfflineFrontend,
    [switch]$PublishedImages,
    [switch]$RequireLocalSecrets,
    [string]$SecretStorePath
)
$ErrorActionPreference = 'Stop'
if ($Bootstrap -and $EnsureLocalAdmin) {
    throw 'Choose either -Bootstrap or -EnsureLocalAdmin, not both.'
}
if ($OfflineFrontend -and $PublishedImages) {
    throw '-OfflineFrontend builds from source and cannot be combined with -PublishedImages.'
}
$root = Split-Path $PSScriptRoot -Parent
Import-Module (Join-Path $PSScriptRoot 'LocalSecrets.psm1') -Force
$requireSecrets = $RequireLocalSecrets -or ![string]::IsNullOrWhiteSpace($SecretStorePath)
if (!$SecretStorePath -and $IsWindows) { $SecretStorePath = Get-LocalSecretStorePath -ProjectName $ProjectName }
Invoke-WithLocalSecretStore -Path $SecretStorePath -ProjectName $ProjectName -Required:$requireSecrets -Operation {
$envFile = Join-Path $root '.env'
if (-not (Test-Path -LiteralPath $envFile)) {
    Copy-Item -LiteralPath (Join-Path $root '.env.example') -Destination $envFile
    throw "Created $envFile. Configure non-secret settings and run scripts\Initialize-LocalSecrets.ps1 for encrypted Windows credentials, or supply passwords using your approved secret source. Then run this command again."
}
& (Join-Path $PSScriptRoot 'Assert-RancherEngine.ps1')
if (!(Test-Path (Join-Path $root 'artifacts\https\localhost.pem')) -or
    !(Test-Path (Join-Path $root 'artifacts\https\localhost-key.pem'))) {
    throw 'Prepare the API service certificate first: .\scripts\Initialize-LocalHttps.ps1'
}
$composeArgs = @('compose', '--project-directory', $root, '--env-file', $envFile, '--project-name', $ProjectName)
if ($PublishedImages) {
    $composeArgs += @('-f', (Join-Path $root 'docker-compose.yaml'), '-f', (Join-Path $root 'docker-compose.release.yaml'))
}
& docker @composeArgs config --quiet
if ($LASTEXITCODE -ne 0) { throw 'Compose configuration is invalid. Correct .env and retry.' }
if ($Bootstrap -or $EnsureLocalAdmin) {
    $resolved = & docker @composeArgs config --format json
    if ($LASTEXITCODE -ne 0) { throw 'Could not resolve the Compose configuration. Correct .env and retry.' }
    $backendEnvironment = ($resolved | ConvertFrom-Json).services.backend.environment
    if ($EnsureLocalAdmin -and ($backendEnvironment.Auth__Mode -cne 'Local' -or
        $backendEnvironment.ASPNETCORE_ENVIRONMENT -ne 'Development')) {
        throw '-EnsureLocalAdmin requires AUTH_MODE=Local and ASPNETCORE_ENVIRONMENT=Development.'
    }
}
if ($Bootstrap) {
    if ($backendEnvironment.Auth__Mode -eq 'Local') {
        $password = [string]$backendEnvironment.LocalAdmin__Password
        if ($password.Length -lt 12 -or $password.Length -gt 128) {
            throw 'Bootstrap requires LOCAL_ADMIN_PASSWORD with 12-128 characters from the encrypted store or approved private configuration.'
        }
    } else {
        $objectId = [string]$backendEnvironment.Bootstrap__AdminObjectId
        $id = [guid]::Empty
        if (-not [guid]::TryParse($objectId, [ref]$id) -or $id -eq [guid]::Empty) {
            throw 'Bootstrap requires BOOTSTRAP_ADMIN_OBJECT_ID in .env (the administrator user object ID).'
        }
    }
}
if ($PublishedImages) {
    Write-Host 'Pulling tagged images and starting the website, API, and SQL Server on Rancher Desktop...'
    & docker @composeArgs up --no-build --pull always --wait --wait-timeout 180
    if ($LASTEXITCODE -ne 0) {
        throw "Published-image deployment did not become healthy. Check registry access, image tags, and logs for $ProjectName."
    }
}
else {
    Write-Host 'Building and starting the website, API, and SQL Server on Rancher Desktop...'
    if ($OfflineFrontend) {
        & (Join-Path $PSScriptRoot 'Build-FrontendOffline.ps1') -Up -Wait -ProjectName $ProjectName
    }
    else {
        & docker @composeArgs up --build --wait --wait-timeout 180
        if ($LASTEXITCODE -ne 0) {
            throw "Deployment did not become healthy. Inspect: docker compose --project-name $ProjectName logs --tail 100"
        }
    }
}
if ($Bootstrap) {
    & docker @composeArgs run --rm --no-deps backend --bootstrap --exit
    if ($LASTEXITCODE -ne 0) { throw 'Administrator bootstrap failed. It refuses to overwrite an existing administrator; do not repeat -Bootstrap after successful initialization.' }
}
if ($EnsureLocalAdmin) {
    & docker @composeArgs run --rm --no-deps backend --ensure-local-admin --exit
    if ($LASTEXITCODE -ne 0) { throw 'Local administrator initialization failed. Review the backend command output above; the SQL volume was retained.' }
}
if ($Seed) {
    & docker @composeArgs run --rm --no-deps backend --seed --exit
    if ($LASTEXITCODE -ne 0) { throw 'Synthetic seed failed. Seeding requires Development, AUTH_MODE=Local, and DEMO_PASSWORD with 12-128 characters.' }
}
$resolved = & docker @composeArgs config --format json
if ($LASTEXITCODE -ne 0) { throw 'Could not resolve the Compose configuration for the readiness check.' }
$frontend = ($resolved | ConvertFrom-Json).services.frontend.environment
$scheme = if ($frontend.TLS_CERT_FILE) { 'https' } else { 'http' }
$ready = Invoke-WebRequest "${scheme}://localhost:8090/health/ready" -UseBasicParsing -TimeoutSec 10
if ($ready.StatusCode -ne 200) { throw 'The website cannot reach the API/database.' }
Write-Host "Ready: ${scheme}://localhost:8090"
Write-Host 'Sign in with the bootstrapped account. Data is retained in the SQL named volume.'
}
