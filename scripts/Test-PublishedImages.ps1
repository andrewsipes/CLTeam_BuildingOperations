#requires -Version 7.5
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$ImagePrefix,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}$')][string]$Tag
)

$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Assert-RancherEngine.ps1') -AllowCiEngine
$curl = Get-Command curl -CommandType Application -TotalCount 1
$root = Split-Path $PSScriptRoot -Parent
$project = "buildingops-image-test-$([Guid]::NewGuid().ToString('N'))"
$scratch = [IO.Directory]::CreateTempSubdirectory('buildingops-image-test-').FullName
$override = Join-Path $scratch 'compose.yaml'
$envFile = Join-Path $scratch 'compose.env'
$compose = @(
    'compose', '--project-directory', $root, '--project-name', $project, '--env-file', $envFile,
    '-f', (Join-Path $root 'docker-compose.yaml'), '-f', (Join-Path $root 'docker-compose.release.yaml'), '-f', $override
)

function Invoke-TestCompose([string]$Failure, [string[]]$Command) {
    & docker @compose @Command
    if ($LASTEXITCODE -ne 0) { throw "$Failure (Compose exit $LASTEXITCODE)." }
}

$environment = @{
    RELEASE_IMAGE_PREFIX = $ImagePrefix
    RELEASE_TAG = $Tag
    AUTH_MODE = 'Local'
    ASPNETCORE_ENVIRONMENT = 'Development'
    MSSQL_SA_PASSWORD = "Sql!$([Guid]::NewGuid().ToString('N'))aZ9"
    LOCAL_ADMIN_USERNAME = 'admin'
    LOCAL_ADMIN_PASSWORD = "Admin!$([Guid]::NewGuid().ToString('N'))aZ9"
    PUBLIC_ORIGIN = 'http://localhost:8090'
    FRONTEND_TLS_CERT_FILE = ''
    FRONTEND_TLS_KEY_FILE = ''
    ENTRA_WEB_CLIENT_ID = ''
    ENTRA_WEB_CLIENT_SECRET = ''
    BOOTSTRAP_ADMIN_OBJECT_ID = ''
}
$previous = @{}
$started = $false
try {
    foreach ($name in $environment.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $environment[$name])
    }
    New-Item -ItemType File -Path $envFile | Out-Null
    $certs = Join-Path $scratch 'certs'
    & (Join-Path $PSScriptRoot 'Initialize-LocalHttps.ps1') -OutputDirectory $certs

    $mount = ConvertTo-Json -InputObject $certs -Compress
    @"
services:
  frontend:
    volumes:
      - type: bind
        source: $mount
        target: /certs
        read_only: true
    ports: !override
      - "127.0.0.1::8090"
  backend:
    command: []
    volumes:
      - type: bind
        source: $mount
        target: /certs
        read_only: true
    ports: !reset []
"@ | Set-Content -LiteralPath $override

    Invoke-TestCompose 'Tagged Compose configuration is invalid' @('config', '--quiet')
    $started = $true
    Invoke-TestCompose 'Could not pull the tagged app images' @('pull', 'frontend', 'backend')
    Invoke-TestCompose 'SQL did not become healthy' @('up', '--no-build', '--wait', '--wait-timeout', '180', 'sql')
    Invoke-TestCompose 'Database migration failed' @('run', '--rm', '--no-deps', 'backend', '--migrate', '--exit')
    Invoke-TestCompose 'Published images did not become healthy' @('up', '--no-build', '--pull', 'never', '--wait', '--wait-timeout', '180')
    Invoke-TestCompose 'Local admin provisioning failed' @('run', '--rm', '--no-deps', 'backend', '--ensure-local-admin', '--exit')
    Invoke-TestCompose 'Synthetic seeding failed' @('run', '--rm', '--no-deps', 'backend', '--seed', '--exit')

    $address = Invoke-TestCompose 'Cannot find the test website port' @('port', 'frontend', '8090')
    if ($address -notmatch '^127\.0\.0\.1:\d+$') { throw 'Expected a dynamically allocated loopback port.' }
    & $curl.Source --fail --silent --show-error --noproxy 127.0.0.1 --max-time 15 `
        --output ([IO.Path]::Combine($scratch, 'ready.json')) "http://$address/health/ready"
    if ($LASTEXITCODE -ne 0) { throw 'HTTP readiness through the website, API, and SQL failed.' }

    $query = "SET NOCOUNT ON; IF NOT EXISTS (SELECT 1 FROM dbo.[__EFMigrationsHistory]) OR (SELECT COUNT(*) FROM dbo.[Buildings]) <> 2 OR (SELECT COUNT(*) FROM dbo.[Units]) <> 6 OR (SELECT COUNT(*) FROM dbo.[LocalCredentials]) <> 1 THROW 51000, 'Expected migrated schema, one local administrator, and the synthetic seed.', 1;"
    Invoke-TestCompose 'Fresh database verification failed' @(
        'exec', '-T', 'sql', 'sh', '-c',
        'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -d BuildingOperations -b -Q "$1"',
        'sh', $query
    )
    Write-Host "PASS: Pulled $ImagePrefix app images at $Tag; HTTP website readiness, migrations, local admin, and two seeded properties verified."
}
finally {
    try {
        if ($started) {
            Invoke-TestCompose "Cleanup failed for disposable project $project" @('down', '--volumes', '--timeout', '15')
        }
    }
    finally {
        foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
        Remove-Item -LiteralPath $scratch -Recurse -Force
    }
}
