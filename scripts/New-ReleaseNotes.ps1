#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$OutputPath,
    [string]$To = 'origin/main',
    [string]$FromTag,
    [string]$Repository = (Split-Path $PSScriptRoot -Parent)
)

$ErrorActionPreference = 'Stop'
$repositoryPath = (Resolve-Path -LiteralPath $Repository).Path
$versionPattern = '\Av(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z'

function Invoke-ReleaseGit([string[]]$Arguments) {
    $result = @(& git -C $repositoryPath @Arguments 2>&1)
    if ($LASTEXITCODE -ne 0) {
        throw "Git $($Arguments[0]) failed: $($result -join "`n")"
    }
    $result | ForEach-Object { "$_" }
}

function Compare-ReleaseVersion([string]$Left, [string]$Right) {
    $leftParts = $Left.Substring(1).Split('.')
    $rightParts = $Right.Substring(1).Split('.')
    for ($index = 0; $index -lt 3; $index++) {
        $leftNumber = [System.Numerics.BigInteger]::Parse($leftParts[$index])
        $rightNumber = [System.Numerics.BigInteger]::Parse($rightParts[$index])
        $comparison = $leftNumber.CompareTo($rightNumber)
        if ($comparison -ne 0) { return $comparison }
    }
    return 0
}

function ConvertTo-MarkdownText([string]$Text) {
    $Text -creplace '([\\`*_\[\]<>|])', '\$1'
}

if ($Version.Length -gt 128 -or $Version -cnotmatch $versionPattern) {
    throw 'Version must use vMAJOR.MINOR.PATCH with no leading zeroes or prerelease suffix.'
}
if ((Invoke-ReleaseGit @('rev-parse', '--is-shallow-repository')) -eq 'true') {
    throw 'A shallow repository cannot establish release history. Fetch full history and tags first.'
}
$tags = @(Invoke-ReleaseGit @('for-each-ref', '--format=%(refname:strip=2)', 'refs/tags/'))
if ($tags -ccontains $Version) {
    throw "Release tag $Version already exists. Existing releases must not be moved or regenerated as new releases."
}
$mainCommit = Invoke-ReleaseGit @('rev-parse', '--verify', 'refs/remotes/origin/main^{commit}')
$targetCommit = Invoke-ReleaseGit @('rev-parse', '--verify', '--end-of-options', "$To^{commit}")
$mainHistory = @(Invoke-ReleaseGit @('rev-list', '--first-parent', $mainCommit))
$targetIndex = [Array]::IndexOf($mainHistory, $targetCommit)
if ($targetIndex -lt 0) {
    throw 'The selected commit must be on origin/main first-parent history.'
}
$targetHistory = @($mainHistory | Select-Object -Skip $targetIndex)
$tagsByCommit = @{}
foreach ($tag in $tags) {
    if ($tag.Length -gt 128 -or $tag -cnotmatch $versionPattern) { continue }
    $commit = Invoke-ReleaseGit @('rev-parse', '--verify', '--end-of-options', "refs/tags/$tag^{commit}")
    if (-not $tagsByCommit.ContainsKey($commit) -or
        (Compare-ReleaseVersion $tag $tagsByCommit[$commit]) -gt 0) {
        $tagsByCommit[$commit] = $tag
    }
}

$baselineTag = $null
$baselineCommit = $null
if ($FromTag) {
    if ($FromTag -cnotmatch $versionPattern -or $tags -cnotcontains $FromTag) {
        throw 'FromTag must identify an existing vMAJOR.MINOR.PATCH release tag.'
    }
    $baselineTag = $FromTag
    $baselineCommit = Invoke-ReleaseGit @('rev-parse', '--verify', '--end-of-options', "refs/tags/$FromTag^{commit}")
    if ($targetHistory -notcontains $baselineCommit) {
        throw 'The baseline tag must be an ancestor on the selected commit''s Main first-parent history.'
    }
}
else {
    foreach ($commit in $targetHistory) {
        if ($tagsByCommit.ContainsKey($commit)) {
            $baselineCommit = $commit
            $baselineTag = $tagsByCommit[$commit]
            break
        }
    }
}
foreach ($commit in $targetHistory) {
    if ($tagsByCommit.ContainsKey($commit) -and
        (Compare-ReleaseVersion $Version $tagsByCommit[$commit]) -le 0) {
        throw 'Version must be greater than every existing release version in the selected Main history.'
    }
}
if ($baselineCommit -eq $targetCommit) {
    throw 'There are no commits after the baseline release.'
}
$range = if ($baselineTag) { "$baselineCommit..$targetCommit" } else { $targetCommit }
$commits = @(Invoke-ReleaseGit @('log', '--reverse', '--no-merges', '--format=%H%x09%s', $range, '--'))
$baseline = if ($baselineTag) { "$baselineTag ($baselineCommit)" } else { 'Initial release (no preceding release tag)' }
$lines = @(
    "# Release notes: $Version",
    '',
    '**Draft for human review.** Commit history is not acceptance, publication, or deployment evidence.',
    '',
    "- Version: $Version",
    "- Selected Main commit: $targetCommit",
    "- Observed origin/main: $mainCommit",
    "- Previous release: $baseline",
    '',
    '## Changes',
    ''
)
foreach ($commit in $commits) {
    $parts = $commit.Split("`t", 2)
    $lines += "- $($parts[0]): $(ConvertTo-MarkdownText $parts[1])"
}
if ($commits.Count -eq 0) {
    $lines += 'No non-merge commits in this range. Review the merge history and release scope explicitly.'
}
$lines += @(
    '',
    '## Review before publication',
    '',
    '- Summarize user-visible changes and link included work items; do not infer acceptance.',
    '- Record migrations/data effects, known issues, compatibility, and rollback.',
    '- Link the version record with the exact image pair, registry digests, and verification evidence.',
    '- Record hosted deployment evidence, or not applicable with its reason.',
    '- Refresh Main/tags and revalidate the selected commit before the team creates a tag.',
    '- Keep this draft unpublished until the release captain and independent reviewer approve.'
)
$fullOutputPath = [IO.Path]::GetFullPath($OutputPath)
$parent = Split-Path $fullOutputPath -Parent
if (-not (Test-Path -LiteralPath $parent)) {
    $null = New-Item -ItemType Directory -Path $parent
}
($lines -join "`n") | Out-File -LiteralPath $fullOutputPath -Encoding utf8 -NoClobber
Write-Host "Draft notes written to $fullOutputPath. No Git refs or remote resources changed."
