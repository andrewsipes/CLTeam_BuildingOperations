#requires -Version 7.5
[CmdletBinding()]
param(
    [ValidatePattern('^[a-z0-9][a-z0-9_-]*$')][string]$ProjectName = 'clteam-building-operations',
    [string]$StorePath,
    [switch]$Generate,
    [switch]$ImportDotEnv,
    [switch]$GenerateMissing,
    [string]$EnvFile = (Join-Path (Split-Path $PSScriptRoot -Parent) '.env')
)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'LocalSecrets.psm1') -Force
if (!$StorePath) { $StorePath = Get-LocalSecretStorePath -ProjectName $ProjectName }
if ($Generate -and $ImportDotEnv) { throw 'Choose fresh generated credentials or import existing credentials, not both.' }
if ($GenerateMissing -and !$ImportDotEnv) { throw '-GenerateMissing requires -ImportDotEnv.' }
if (Test-Path -LiteralPath $StorePath) { throw 'The encrypted store already exists; it will not be overwritten.' }
$names = @('MSSQL_SA_PASSWORD', 'MSSQL_APP_PASSWORD', 'DEMO_PASSWORD', 'LOCAL_ADMIN_PASSWORD')
$secrets = @{}
$cleanLines = $null
$scratch = $null
try {
    if ($ImportDotEnv) {
        $lines = [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $EnvFile).Path)
        $cleanLines = foreach ($line in $lines) {
            if ($line -match '^\s*(?:export\s+)?(MSSQL_SA_PASSWORD|MSSQL_APP_PASSWORD|DEMO_PASSWORD|LOCAL_ADMIN_PASSWORD)\s*=(.*)$') {
                $name = $Matches[1]
                $value = $Matches[2].Trim()
                if ($value -match '^[''"]' -and $value -notmatch '^(?:''[^'']*''|"(?:[^"\\]|\\.)*")\s*(?:#.*)?$') {
                    throw "Multiline or unsupported quoted ${name}: import it interactively instead."
                }
                "$name="
            } else { $line }
        }
        $scratch = [IO.Directory]::CreateTempSubdirectory('buildingops-secret-import-').FullName
        $probe = Join-Path $scratch 'compose.json'
        $environment = @{}
        foreach ($name in $names) { $environment[$name] = '${' + $name + ':-}' }
        @{ services = @{ probe = @{ image = 'buildingops-config-only:never-run'; environment = $environment } } } |
            ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $probe
        $previous = @{}
        try {
            foreach ($name in $names) {
                $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
                [Environment]::SetEnvironmentVariable($name, [NullString]::Value, 'Process')
            }
            $resolved = & docker compose --env-file $EnvFile -f $probe config --format json 2>$null
            if ($LASTEXITCODE -ne 0) { throw 'Compose could not parse the private .env. No credentials were changed.' }
            $values = ($resolved | ConvertFrom-Json -AsHashtable).services.probe.environment
            foreach ($name in $names) { $secrets[$name] = [string]$values[$name] }
        }
        finally {
            foreach ($name in $previous.Keys) {
                if ($null -eq $previous[$name]) {
                    [Environment]::SetEnvironmentVariable($name, [NullString]::Value, 'Process')
                } else {
                    [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
                }
            }
        }
    }
    foreach ($name in $names) {
        if ($ImportDotEnv -and ![string]::IsNullOrWhiteSpace($secrets[$name])) { continue }
        if ($Generate -or $GenerateMissing) {
            $secrets[$name] = 'Local!' + [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
        } elseif ($ImportDotEnv) {
            throw "$name is missing. Use -GenerateMissing only for identities that have not already been provisioned."
        } else {
            $secure = Read-Host "Existing $name (never generate a replacement for a retained SQL database)" -AsSecureString
            $credential = [Net.NetworkCredential]::new('', $secure)
            $secrets[$name] = $credential.Password
            $secure.Dispose()
        }
    }
    Write-LocalSecretStore -Path $StorePath -ProjectName $ProjectName -Secrets $secrets
    $verified = Read-LocalSecretStore -Path $StorePath -ProjectName $ProjectName
    foreach ($name in $names) {
        if ($verified[$name] -cne $secrets[$name]) { throw 'Encrypted credential verification failed; the .env source was retained.' }
    }
    if ($ImportDotEnv) {
        [IO.File]::WriteAllLines((Resolve-Path -LiteralPath $EnvFile).Path, [string[]]$cleanLines, [Text.UTF8Encoding]::new($false))
    }
    Write-Host "Verified Windows CurrentUser DPAPI store: $StorePath"
    if ($ImportDotEnv) { Write-Host 'The four password assignments were cleared from .env after encrypted round-trip verification.' }
    Write-Host 'No database, account password, container, or existing store was changed.'
}
finally {
    if ($scratch) { Remove-Item -LiteralPath $scratch -Recurse -Force }
}
