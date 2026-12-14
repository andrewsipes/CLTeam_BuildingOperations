#requires -Version 7.0
$ErrorActionPreference = 'Stop'
$generator = Join-Path $PSScriptRoot 'New-ReleaseNotes.ps1'
$workspace = Join-Path ([IO.Path]::GetTempPath()) "ops-c08-tests-$([guid]::NewGuid().ToString('N'))"
$null = New-Item -ItemType Directory -Path $workspace
$emptyHooks = Join-Path $workspace 'hooks'
$null = New-Item -ItemType Directory -Path $emptyHooks
$script:checks = 0

function Invoke-TestGit([string]$Path, [string[]]$Arguments) {
    $result = @(& git -C $Path -c "core.hooksPath=$emptyHooks" -c commit.gpgSign=false -c tag.gpgSign=false @Arguments 2>&1)
    if ($LASTEXITCODE -ne 0) { throw "Fixture Git failure: $($result -join "`n")" }
    $result | ForEach-Object { "$_" }
}

function Add-TestCommit([string]$Path, [string]$Subject) {
    Invoke-TestGit $Path @('commit', '--quiet', '--allow-empty', '-m', $Subject) | Out-Null
    Invoke-TestGit $Path @('rev-parse', 'HEAD')
}

function New-TestRepository([string]$Name) {
    $path = Join-Path $workspace $Name
    $null = New-Item -ItemType Directory -Path $path
    Invoke-TestGit $path @('init', '--quiet', '--initial-branch=main') | Out-Null
    Invoke-TestGit $path @('config', 'user.name', 'Release fixture') | Out-Null
    Invoke-TestGit $path @('config', 'user.email', 'release-fixture@example.test') | Out-Null
    $null = Add-TestCommit $path 'feat: initial application'
    $path
}

function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}

function Expect-Rejection([hashtable]$Parameters, [string]$Message) {
    $script:checks++
    try { & $generator @Parameters | Out-Null }
    catch {
        if ($_.Exception.Message -notlike "*$Message*") { throw }
        return
    }
    throw "Expected rejection: $Message"
}

try {
    $repo = New-TestRepository 'history with spaces'
    $first = Invoke-TestGit $repo @('rev-parse', 'HEAD')
    Invoke-TestGit $repo @('tag', 'v0.1.0') | Out-Null
    $second = Add-TestCommit $repo 'feat: billing (#20)'
    Invoke-TestGit $repo @('tag', '-a', 'v0.2.0', '-m', 'Reviewed release') | Out-Null
    Invoke-TestGit $repo @('tag', 'v0.1.9') | Out-Null
    Invoke-TestGit $repo @('tag', 'not-a-release') | Out-Null
    Invoke-TestGit $repo @('checkout', '--quiet', '-b', 'feature', $first) | Out-Null
    $side = Add-TestCommit $repo 'fix: <unsafe> [label] *format*'
    Invoke-TestGit $repo @('tag', 'v0.9.0') | Out-Null
    Invoke-TestGit $repo @('checkout', '--quiet', 'main') | Out-Null
    Invoke-TestGit $repo @('merge', '--quiet', '--no-ff', 'feature', '-m', 'Merge feature') | Out-Null
    $target = Add-TestCommit $repo 'fix: release verification (#21)'
    Invoke-TestGit $repo @('checkout', '--quiet', '-b', 'unmerged', $first) | Out-Null
    $unmerged = Add-TestCommit $repo 'feat: not approved for Main'
    Invoke-TestGit $repo @('checkout', '--quiet', 'main') | Out-Null
    Invoke-TestGit $repo @('update-ref', 'refs/remotes/origin/main', $target) | Out-Null
    $refsBefore = Invoke-TestGit $repo @('show-ref')
    $statusBefore = Invoke-TestGit $repo @('status', '--porcelain')
    $output = Join-Path $workspace 'notes.md'
    $parameters = @{ Repository = $repo; Version = 'v0.3.0'; OutputPath = $output }

    & $generator @parameters
    $notes = Get-Content -LiteralPath $output -Raw
    Assert-True ($notes.Contains("Previous release: v0.2.0 ($second)")) 'Automatic baseline must peel annotated tags and choose the highest version.'
    Assert-True ($notes.Contains($side) -and $notes.Contains($target)) 'Notes must include merged feature work and the selected Main commit.'
    Assert-True (-not $notes.Contains("$second`: feat: billing")) 'The previous release must be excluded.'
    Assert-True ($notes.Contains('\<unsafe\> \[label\] \*format\*')) 'Commit subjects must be escaped as Markdown text.'
    $script:checks++
    Expect-Rejection $parameters 'already exists'
    Assert-True ((Get-Content -LiteralPath $output -Raw) -eq $notes) 'Existing draft was overwritten.'

    $parameters.OutputPath = Join-Path $workspace 'explicit notes.md'
    $parameters.FromTag = 'v0.1.0'
    & $generator @parameters
    Assert-True ((Get-Content -LiteralPath $parameters.OutputPath -Raw).Contains("$second`: feat: billing")) 'An explicit earlier baseline must include subsequent work.'
    $script:checks++
    $parameters.Remove('FromTag')
    $parameters.OutputPath = Join-Path $workspace 'rejected.md'

    foreach ($version in @('1.2.3', 'v01.2.3', 'v1.02.3', 'v1.2.03', 'v1.2.3-rc.1', 'V1.2.3', 'v1.2.3/extra', "v1.2.3`n", ('v' + ('1' * 125) + '.0.0'))) {
        $invalid = $parameters.Clone()
        $invalid.Version = $version
        Expect-Rejection $invalid 'Version must use'
    }
    $invalid = $parameters.Clone()
    $invalid.Version = 'v0.2.0'
    Expect-Rejection $invalid 'already exists'
    $invalid.Version = 'v0.1.8'
    Expect-Rejection $invalid 'Version must be greater'
    $invalid.Version = 'v0.3.0'
    $invalid.To = $side
    Expect-Rejection $invalid 'first-parent history'
    $invalid.To = $unmerged
    Expect-Rejection $invalid 'first-parent history'
    $invalid.To = 'missing-revision'
    Expect-Rejection $invalid 'Git rev-parse failed'
    $invalid.To = '--help'
    Expect-Rejection $invalid 'Git rev-parse failed'
    $invalid.To = 'origin/main'
    $invalid.FromTag = 'v0.9.0'
    Expect-Rejection $invalid 'baseline tag must be an ancestor'
    $invalid.FromTag = 'missing-tag'
    Expect-Rejection $invalid 'FromTag must identify'
    $invalid.FromTag = 'v0.2.0'
    $invalid.To = $second
    Expect-Rejection $invalid 'no commits after the baseline'
    $invalid.FromTag = 'v0.2.0'
    $invalid.To = $first
    Expect-Rejection $invalid 'baseline tag must be an ancestor'
    Assert-True (-not (Test-Path -LiteralPath $parameters.OutputPath)) 'Rejected input must not create output.'
    Assert-True (($refsBefore -join "`n") -eq ((Invoke-TestGit $repo @('show-ref')) -join "`n")) 'Generation changed Git refs.'
    Assert-True (($statusBefore -join "`n") -eq ((Invoke-TestGit $repo @('status', '--porcelain')) -join "`n")) 'Generation changed repository files.'

    $initial = New-TestRepository 'initial'
    $initialCommit = Invoke-TestGit $initial @('rev-parse', 'HEAD')
    Invoke-TestGit $initial @('update-ref', 'refs/remotes/origin/main', $initialCommit) | Out-Null
    $initialOutput = Join-Path $workspace 'initial.md'
    & $generator -Repository $initial -Version v0.1.0 -OutputPath $initialOutput
    $initialNotes = Get-Content -LiteralPath $initialOutput -Raw
    Assert-True ($initialNotes.Contains('Initial release (no preceding release tag)') -and $initialNotes.Contains($initialCommit)) 'Initial notes must contain the initial history.'
    $script:checks++

    $shallow = Join-Path $workspace 'shallow'
    $sourceUrl = ([uri]("$repo" + [IO.Path]::DirectorySeparatorChar)).AbsoluteUri
    Invoke-TestGit $workspace @('clone', '--quiet', '--depth', '1', '--branch', 'main', $sourceUrl, $shallow) | Out-Null
    Expect-Rejection @{ Repository = $shallow; Version = 'v0.3.0'; OutputPath = (Join-Path $workspace 'shallow.md') } 'shallow repository'
    Write-Host "PASS: $script:checks release-note scenarios; fixture refs/worktree preserved; no remote writes."
}
finally {
    Remove-Item -LiteralPath $workspace -Recurse -Force
}
