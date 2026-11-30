$ErrorActionPreference = 'Stop'
$guard = Join-Path $PSScriptRoot 'Assert-RancherEngine.ps1'
$originalCi = $env:GITHUB_ACTIONS
function docker {
    if ($args[0] -ne 'info') { throw 'The guard attempted a state-changing command.' }
    $global:LASTEXITCODE = $script:engineExit
    $script:engineDescription
}
function Expect-Rejection([string]$message, [switch]$Ci) {
    $rejected = $false
    try { . $guard -AllowCiEngine:$Ci }
    catch {
        if ($_.Exception.Message -notlike "*$message*") { throw }
        $rejected = $true
    }
    if (-not $rejected) { throw "Expected engine rejection: $message" }
}
try {
    $env:GITHUB_ACTIONS = ''
    $script:engineExit = 0
    $script:engineDescription = 'Docker Desktop|docker-desktop'
    Expect-Rejection 'Docker Desktop is not supported'
    $script:engineDescription = 'Ubuntu|shared-engine'
    Expect-Rejection 'not identifiable as Rancher Desktop'
    $script:engineExit = 1
    Expect-Rejection 'Cannot connect to Rancher Desktop'
    $script:engineExit = 0
    $script:engineDescription = 'Rancher Desktop WSL Distribution (containerized)|synthetic-host'
    . $guard
    $env:GITHUB_ACTIONS = 'true'
    $script:engineDescription = 'Ubuntu|ci-runner'
    . $guard -AllowCiEngine
    Expect-Rejection 'not identifiable as Rancher Desktop'
    $script:engineDescription = 'Docker Desktop|docker-desktop'
    Expect-Rejection 'Docker Desktop is not supported' -Ci
    Write-Host 'PASS: 7 Rancher/CI guard cases; no containers started.'
}
finally { $env:GITHUB_ACTIONS = $originalCi }
