#requires -Version 7.5
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$ImagePrefix,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}$')][string]$Tag,
    [switch]$LocalImages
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
    '-f', (Join-Path $root 'docker-compose.yaml'), '-f', (Join-Path $root 'docker-compose.https.yaml'),
    '-f', (Join-Path $root 'docker-compose.release.yaml'), '-f', $override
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
    MSSQL_APP_PASSWORD = "App!$([Guid]::NewGuid().ToString('N'))aZ9"
    DEMO_PASSWORD = "Demo!$([Guid]::NewGuid().ToString('N'))aZ9"
    DEMO_REFERENCE_DATE = [DateTime]::UtcNow.ToString('yyyy-MM-dd', [cultureinfo]::InvariantCulture)
    DEMO_RANDOM_SEED = '42'
    LOCAL_ADMIN_USERNAME = 'admin'
    LOCAL_ADMIN_PASSWORD = "Admin!$([Guid]::NewGuid().ToString('N'))aZ9"
    PUBLIC_ORIGIN = 'https://localhost:8090'
    FRONTEND_TLS_CERT_FILE = '/certs/localhost.pem'
    FRONTEND_TLS_KEY_FILE = '/certs/localhost-key.pem'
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
    if (!$LocalImages) {
        Invoke-TestCompose 'Could not pull the tagged app images' @('pull', 'frontend', 'backend', 'migrate')
    }
    Invoke-TestCompose 'SQL did not become healthy' @('up', '--no-build', '--wait', '--wait-timeout', '180', 'sql')
    Invoke-TestCompose 'Database migration and application login provisioning failed' @('run', '--rm', '--no-deps', 'migrate')
    Invoke-TestCompose 'Published images did not become healthy' @('up', '--no-build', '--pull', 'never', '--wait', '--wait-timeout', '180')
    Invoke-TestCompose 'Local admin provisioning failed' @('run', '--rm', '--no-deps', 'backend', '--ensure-local-admin', '--exit')
    Invoke-TestCompose 'Synthetic seeding failed' @('run', '--rm', '--no-deps', 'backend', '--seed', '--exit')

    $address = Invoke-TestCompose 'Cannot find the test website port' @('port', 'frontend', '8090')
    if ($address -notmatch '^127\.0\.0\.1:\d+$') { throw 'Expected a dynamically allocated loopback port.' }
    & $curl.Source --fail --silent --show-error --noproxy 127.0.0.1 --max-time 15 `
        --cacert (Join-Path $certs 'localhost.pem') `
        --output ([IO.Path]::Combine($scratch, 'ready.json')) "https://$address/health/ready"
    if ($LASTEXITCODE -ne 0) { throw 'HTTPS readiness through the website, API, and SQL failed.' }

    $query = "SET NOCOUNT ON; IF NOT EXISTS (SELECT 1 FROM dbo.[__EFMigrationsHistory]) OR (SELECT COUNT(*) FROM dbo.[Buildings]) <> 2 OR (SELECT COUNT(*) FROM dbo.[Units]) <> 60 OR (SELECT COUNT(*) FROM dbo.[People]) < 100 OR (SELECT COUNT(*) FROM dbo.[LocalCredentials]) <> 5 OR (SELECT COUNT(*) FROM dbo.[Statements]) <> 720 OR (SELECT COUNT(*) FROM dbo.[WorkOrders]) <> 300 THROW 51000, 'Expected migrated schema, local administrator, and complete PX-08 seed.', 1;"
    Invoke-TestCompose 'Fresh database verification failed' @(
        'exec', '-T', 'sql', 'sh', '-c',
        'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -d BuildingOperations -b -Q "$1"',
        'sh', $query
    )
    & (Join-Path $PSScriptRoot 'Test-SignatureScenarios.ps1') -BaseUrl "https://$address" -CertificatePath (Join-Path $certs 'localhost.pem')
    & (Join-Path $PSScriptRoot 'Test-SignatureScenarios.ps1') -BaseUrl "https://$address" -CertificatePath (Join-Path $certs 'localhost.pem')
    $source = if ($LocalImages) { 'Locally built' } else { 'Pulled' }
    Write-Host "PASS: $source $ImagePrefix app images at $Tag; controlled migration, least-privilege API, PX-08 seed, and both signature scenarios verified."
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
