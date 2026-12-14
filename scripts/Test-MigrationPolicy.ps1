[CmdletBinding()]
param([string]$BaseRef = 'origin/preview')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    & git rev-parse --verify $BaseRef *> $null
    if ($LASTEXITCODE -ne 0) { throw "Migration review baseline $BaseRef does not exist." }
    $migrations = Get-ChildItem backend/Migrations -Filter '*.cs' |
        Where-Object { $_.Name -notin @('OperationsDbContextModelSnapshot.cs', 'ImmutableHistory.cs') -and $_.Name -notlike '*.Designer.cs' }
    $timestamps = @{}
    foreach ($migration in $migrations) {
        if ($migration.Name -cnotmatch '^(\d{14})_([A-Z][A-Za-z0-9]+)\.cs$') {
            throw "Migration $($migration.Name) must use <yyyyMMddHHmmss>_<DescriptivePascalCase>.cs."
        }
        $timestamp = $Matches[1]
        $null = [datetime]::ParseExact($timestamp, 'yyyyMMddHHmmss', [cultureinfo]::InvariantCulture)
        if ($timestamps.ContainsKey($timestamp)) { throw "Duplicate migration timestamp: $timestamp" }
        $timestamps[$timestamp] = $true
        if (!(Test-Path -LiteralPath (Join-Path $migration.DirectoryName "$($migration.BaseName).Designer.cs"))) {
            throw "Missing EF designer metadata for $($migration.Name)."
        }
    }
    $changed = & git diff --no-renames --name-only $BaseRef -- backend/Migrations
    if ($LASTEXITCODE -ne 0) { throw 'Could not compare migration history.' }
    $integrated = @(& git ls-tree -r --name-only $BaseRef -- backend/Migrations)
    if ($LASTEXITCODE -ne 0) { throw 'Could not read integrated migration history.' }
    foreach ($path in $changed) {
        if ($path -notmatch '/\d{14}_[^/]+\.cs$|/ImmutableHistory\.cs$') { continue }
        if ($path -in $integrated) {
            throw "Do not edit or remove an integrated migration: $path. Add a forward migration."
        }
    }
    Write-Host "PASS: $($migrations.Count) versioned migrations; naming/metadata valid; integrated history unchanged from $BaseRef."
}
finally { Pop-Location }
