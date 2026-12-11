$ErrorActionPreference = 'Stop'
$scratch = [IO.Directory]::CreateTempSubdirectory('buildingops-migration-policy-').FullName
$scripts = [IO.Directory]::CreateDirectory((Join-Path $scratch 'scripts')).FullName
$migrations = [IO.Directory]::CreateDirectory((Join-Path $scratch 'backend\Migrations')).FullName
$policy = Join-Path $scripts 'Test-MigrationPolicy.ps1'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Test-MigrationPolicy.ps1') -Destination $policy
$original = '20260101000000_Original'
$addition = '20260102000000_AddMeter'
$previousState = Get-Variable BuildingOpsMigrationPolicyTestState -Scope Global -ErrorAction SilentlyContinue
$previousStateValue = if ($previousState) { $previousState.Value } else { $null }
$global:BuildingOpsMigrationPolicyTestState = @{
    Integrated = @("backend/Migrations/$original.cs", "backend/Migrations/$original.Designer.cs", 'backend/Migrations/ImmutableHistory.cs')
    Changed = @()
}

function git {
    $global:LASTEXITCODE = 0
    switch ($args[0]) {
        'rev-parse' { 'synthetic-baseline' }
        'ls-tree' { $global:BuildingOpsMigrationPolicyTestState.Integrated }
        'diff' {
            if ('--no-renames' -notin $args) { throw 'Rename detection could hide an integrated migration deletion.' }
            $global:BuildingOpsMigrationPolicyTestState.Changed
        }
        default { throw "Unexpected git operation: $($args[0])" }
    }
}

function Add-Fixture([string]$Name, [switch]$WithoutDesigner) {
    [IO.File]::WriteAllText((Join-Path $migrations "$Name.cs"), '// Synthetic filename-policy fixture.')
    if (!$WithoutDesigner) {
        [IO.File]::WriteAllText((Join-Path $migrations "$Name.Designer.cs"), '// Synthetic metadata fixture.')
    }
}

function Reset-Fixture {
    foreach ($file in Get-ChildItem -LiteralPath $migrations -File) { Remove-Item -LiteralPath $file.FullName }
    Add-Fixture $original
    [IO.File]::WriteAllText((Join-Path $migrations 'ImmutableHistory.cs'), '// Legacy fixture.')
    $global:BuildingOpsMigrationPolicyTestState.Changed = @()
}

function Expect-Rejection([string]$Message) {
    try { & $policy; throw "Expected rejection: $Message" }
    catch {
        if ($_.Exception.Message -notlike "*$Message*" -or $_.Exception.Message -like 'Expected rejection:*') { throw }
    }
}

try {
    Reset-Fixture
    & $policy
    Add-Fixture $addition
    $global:BuildingOpsMigrationPolicyTestState.Changed = @("backend/Migrations/$addition.cs", "backend/Migrations/$addition.Designer.cs")
    & $policy

    Reset-Fixture
    Add-Fixture 'BadMigrationName'
    Expect-Rejection 'must use'
    Reset-Fixture
    Add-Fixture $addition -WithoutDesigner
    Expect-Rejection 'Missing EF designer metadata'
    Reset-Fixture
    $global:BuildingOpsMigrationPolicyTestState.Changed = @("backend/Migrations/$original.cs")
    Expect-Rejection 'Do not edit or remove an integrated migration'
    Reset-Fixture
    Remove-Item -LiteralPath (Join-Path $migrations "$original.cs")
    Remove-Item -LiteralPath (Join-Path $migrations "$original.Designer.cs")
    $global:BuildingOpsMigrationPolicyTestState.Changed = @("backend/Migrations/$original.cs", "backend/Migrations/$original.Designer.cs")
    Expect-Rejection 'Do not edit or remove an integrated migration'
    Reset-Fixture
    Move-Item -LiteralPath (Join-Path $migrations "$original.cs") -Destination (Join-Path $migrations "$addition.cs")
    Move-Item -LiteralPath (Join-Path $migrations "$original.Designer.cs") -Destination (Join-Path $migrations "$addition.Designer.cs")
    $global:BuildingOpsMigrationPolicyTestState.Changed = @("backend/Migrations/$original.cs", "backend/Migrations/$original.Designer.cs",
        "backend/Migrations/$addition.cs", "backend/Migrations/$addition.Designer.cs")
    Expect-Rejection 'Do not edit or remove an integrated migration'
    Reset-Fixture
    $global:BuildingOpsMigrationPolicyTestState.Changed = @('backend/Migrations/ImmutableHistory.cs')
    Expect-Rejection 'Do not edit or remove an integrated migration'
    Reset-Fixture
    Add-Fixture '20260101000000_Duplicate'
    Expect-Rejection 'Duplicate migration timestamp'
    Write-Host 'PASS: 9 migration-policy cases; synthetic Git responses, no commits or real migration changes.'
}
finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force
    if ($previousState) { $global:BuildingOpsMigrationPolicyTestState = $previousStateValue }
    else { Remove-Variable BuildingOpsMigrationPolicyTestState -Scope Global }
}
