param([Parameter(Mandatory = $true)][string]$BaseRevision)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root

try {
    $changedPaths = @(git diff --name-only --diff-filter=ACMR $BaseRevision HEAD -- backend backend.Tests)
    if ($LASTEXITCODE -ne 0) { throw 'Failed to compare the base revision with HEAD.' }

    $projects = @(
        @{ Path = 'backend/backend.csproj'; Prefix = 'backend/' },
        @{ Path = 'backend.Tests/backend.Tests.csproj'; Prefix = 'backend.Tests/' }
    )
    $checkedProjects = 0

    foreach ($project in $projects) {
        $files = @(
            $changedPaths | Where-Object {
                $_.StartsWith($project.Prefix, [System.StringComparison]::Ordinal) -and
                $_.EndsWith('.cs', [System.StringComparison]::OrdinalIgnoreCase)
            }
        )
        if ($files.Count -eq 0) { continue }

        $arguments = @(
            'format',
            'whitespace',
            $project.Path,
            '--verify-no-changes',
            '--no-restore',
            '--include'
        ) + $files
        & dotnet @arguments
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        $checkedProjects++
    }

    if ($checkedProjects -eq 0) {
        Write-Output 'No changed C# files to format-check.'
    }
}
finally {
    Pop-Location
}
