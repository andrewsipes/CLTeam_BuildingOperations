[CmdletBinding()]
param(
    [switch]$Bootstrap,
    [switch]$Seed,
    [ValidatePattern('^[a-z0-9][a-z0-9_-]*$')]
    [string]$ProjectName = 'clteam-building-operations'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$envFile = Join-Path $root '.env'
if (-not (Test-Path -LiteralPath $envFile)) {
    Copy-Item -LiteralPath (Join-Path $root '.env.example') -Destination $envFile
    throw "Created $envFile. Set the SQL and local administrator passwords (or configure Entra mode), then run this command again."
}
& (Join-Path $PSScriptRoot 'Assert-RancherEngine.ps1')
if (!(Test-Path (Join-Path $root 'artifacts\https\localhost.pem')) -or
    !(Test-Path (Join-Path $root 'artifacts\https\localhost-key.pem'))) {
    throw 'Prepare local HTTPS first: .\scripts\Initialize-LocalHttps.ps1 -Trust'
}
$composeArgs = @('compose', '--project-directory', $root, '--env-file', $envFile, '--project-name', $ProjectName)
& docker @composeArgs config --quiet
if ($LASTEXITCODE -ne 0) { throw 'Compose configuration is invalid. Correct .env and retry.' }
if ($Bootstrap) {
    $configuration = & docker @composeArgs config --format json | ConvertFrom-Json
    if ($configuration.services.backend.environment.Auth__Mode -eq 'Local') {
        $password = [string]$configuration.services.backend.environment.LocalAdmin__Password
        if ($password.Length -lt 12 -or $password.Length -gt 128) {
            throw 'Bootstrap requires LOCAL_ADMIN_PASSWORD with 12-128 characters in .env.'
        }
    } else {
        $objectId = [string]$configuration.services.backend.environment.Bootstrap__AdminObjectId
        $id = [guid]::Empty
        if (-not [guid]::TryParse($objectId, [ref]$id) -or $id -eq [guid]::Empty) {
            throw 'Bootstrap requires BOOTSTRAP_ADMIN_OBJECT_ID in .env (the administrator user object ID).'
        }
    }
}
Write-Host 'Building and starting the website, API, and SQL Server on Rancher Desktop...'
& docker @composeArgs up --build --wait --wait-timeout 180
if ($LASTEXITCODE -ne 0) {
    throw "Deployment did not become healthy. Inspect: docker compose --project-name $ProjectName logs --tail 100"
}
if ($Bootstrap) {
    & docker @composeArgs run --rm --no-deps backend --bootstrap --exit
    if ($LASTEXITCODE -ne 0) { throw 'Administrator bootstrap failed. It refuses to overwrite an existing administrator; do not repeat -Bootstrap after successful initialization.' }
}
if ($Seed) {
    & docker @composeArgs run --rm --no-deps backend --seed --exit
    if ($LASTEXITCODE -ne 0) { throw 'Synthetic seed failed. Seeding is permitted only with ASPNETCORE_ENVIRONMENT=Development.' }
}
$ready = Invoke-WebRequest 'https://localhost:8090/health/ready' -UseBasicParsing -TimeoutSec 10
if ($ready.StatusCode -ne 200) { throw 'The website cannot reach the API/database.' }
Write-Host 'Ready: https://localhost:8090'
Write-Host 'Sign in with the bootstrapped account. Data is retained in the SQL named volume.'
