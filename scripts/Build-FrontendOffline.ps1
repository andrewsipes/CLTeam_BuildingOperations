[CmdletBinding()]
param(
    [switch]$Up,
    [switch]$Wait,
    [ValidatePattern('^[a-z0-9][a-z0-9_-]*$')]
    [string]$ProjectName
)

$ErrorActionPreference = 'Stop'
if ($Wait -and -not $Up) { throw '-Wait requires -Up.' }
$root = Split-Path $PSScriptRoot -Parent
$composeCommand = if ($Up) { @('up', '--build') } else { @('build', 'frontend') }
$composeOptions = @()
if ($ProjectName) { $composeOptions += @('--project-name', $ProjectName) }
if ($Wait) {
    $envFile = Join-Path $root '.env'
    if (Test-Path -LiteralPath $envFile -PathType Leaf) { $composeOptions += @('--env-file', $envFile) }
    $composeCommand += @('--wait', '--wait-timeout', '180')
}
$npmCommand = if ($IsWindows) { 'npm.cmd' } else { 'npm' }
$platform = $env:DOCKER_DEFAULT_PLATFORM
if (-not $platform) {
    $platform = & docker info --format 'linux/{{.Architecture}}'
    if ($LASTEXITCODE -ne 0) { throw 'Could not determine the Docker platform. Check that the engine is running.' }
}
$cpu = switch -CaseSensitive ($platform) {
    { $_ -cin @('linux/amd64', 'linux/x86_64') } { 'x64' }
    { $_ -cin @('linux/arm64', 'linux/arm64/v8', 'linux/aarch64') } { 'arm64' }
    default { throw "Unsupported Docker platform for the frontend cache: $platform" }
}

$registry = $env:NPM_REGISTRY
if (-not $registry) {
    $npmConfiguration = & $npmCommand config list
    if ($LASTEXITCODE -ne 0) { throw 'Could not read the configured npm feed.' }
    $configuredRegistry = [regex]::Match(($npmConfiguration -join "`n"), '(?m)^registry = "([^"]+)"\s*$')
    if ($configuredRegistry.Success) {
        $registry = $configuredRegistry.Groups[1].Value
    } elseif ($env:HTTPS_PROXY -or $env:HTTP_PROXY -or
        ($npmConfiguration -match '^(https-proxy|proxy) = "')) {
        $registry = & $npmCommand config get registry
        if ($LASTEXITCODE -ne 0) { throw 'Could not read the proxied npm feed.' }
    } else {
        $registry = 'https://packagefeedproxy.microsoft.io/npm/'
    }
}
$scratch = [IO.Directory]::CreateTempSubdirectory('buildingops-frontend-').FullName
$npmCache = Join-Path $scratch 'npm-cache'
$dependencies = Join-Path $scratch 'dependencies'
$oldCache = $env:FRONTEND_NPM_CACHE_DIR
$oldRegistry = $env:NPM_REGISTRY

try {
    Copy-Item -LiteralPath (Join-Path $root 'frontend' 'package.json'),
        (Join-Path $root 'frontend' 'package-lock.json') -Destination $scratch
    Push-Location $scratch
    try {
        & $npmCommand exec --yes "--registry=$registry" --package=npm@11.19.1 -- `
            npm ci "--registry=$registry" "--cache=$npmCache" --os=linux "--cpu=$cpu" --libc=glibc --ignore-scripts --no-audit --no-fund
        if ($LASTEXITCODE -ne 0) { throw 'npm failed to populate the Linux package cache.' }
    }
    finally { Pop-Location }

    New-Item -ItemType Directory -Path $dependencies | Out-Null
    Move-Item -LiteralPath (Join-Path $npmCache '_cacache' 'content-v2') -Destination $dependencies
    $env:FRONTEND_NPM_CACHE_DIR = $dependencies
    $env:NPM_REGISTRY = $registry
    Push-Location $root
    try {
        & docker compose @composeOptions -f docker-compose.yaml -f docker-compose.frontend-offline.yaml @composeCommand
        if ($LASTEXITCODE -ne 0) { throw 'The offline frontend Compose command failed.' }
    }
    finally { Pop-Location }
}
finally {
    [Environment]::SetEnvironmentVariable('FRONTEND_NPM_CACHE_DIR', $oldCache)
    [Environment]::SetEnvironmentVariable('NPM_REGISTRY', $oldRegistry)
    Remove-Item -LiteralPath $scratch -Recurse -Force
}
