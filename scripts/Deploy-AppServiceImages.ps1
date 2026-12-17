#Requires -Version 7.0
param(
    [string]$Ref = $env:GITHUB_REF,
    [string]$BuildId = $env:EXPECTED_BUILD_ID,
    [string]$Subscription = $env:AZURE_SUBSCRIPTION,
    [string]$FrontendImage = $env:FRONTEND_IMAGE,
    [string]$BackendImage = $env:BACKEND_IMAGE,
    [switch]$PreflightOnly
)

$ErrorActionPreference = 'Stop'
if ($Subscription -ne '3c8ffff1-bc39-4306-830b-214aae68b00b') {
    throw 'Expected the Building Operations hosting subscription.'
}
if ($BuildId -cnotmatch '^[0-9]+-[0-9]+$') { throw 'Expected the verified delivery build ID.' }
$prefix = 'clteambuildgoperationscontainerregistry.azurecr.io/building-operations'
$targets = @(
    @{ App = 'api'; Repository = 'backend'; Image = $BackendImage }
    @{ App = 'web'; Repository = 'frontend'; Image = $FrontendImage }
)
foreach ($target in $targets) {
    $pattern = '^' + [regex]::Escape("$prefix-$($target.Repository)@sha256:") + '[0-9a-f]{64}$'
    if ($target.Image -cnotmatch $pattern) { throw "Expected a verified $($target.Repository) registry digest." }
}

$slot = ''
$hostSuffix = ''
if ($Ref -ceq 'refs/heads/preview') {
    $slot = '/slots/staging'
    $hostSuffix = '-staging'
}
elseif ($Ref -cnotmatch '^refs/tags/v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') {
    throw 'Deploy only Preview or a validated stable release tag.'
}

function Read-Image([string]$Uri) {
    $image = az rest --method get --url $Uri --subscription $Subscription `
        --query properties.linuxFxVersion --output tsv --only-show-errors
    if ($LASTEXITCODE -ne 0 -or !$image -or $image -cnotmatch '^DOCKER\|[^|\s]+$') {
        throw 'Could not verify the current App Service container reference.'
    }
    $image
}

$base = "https://management.azure.com/subscriptions/$Subscription/resourceGroups/CLTeam_BuildingOperations-rg/providers/Microsoft.Web/sites"
$origin = "https://cltteam-building-operations-web$hostSuffix.azurewebsites.net"
foreach ($target in $targets) {
    $target.Uri = "$base/cltteam-building-operations-$($target.App)$slot/config/web?api-version=2024-11-01"
    $target.Previous = Read-Image $target.Uri
    $message = "- $($target.Repository) at ${origin}: previous ``$($target.Previous)``; requested ``$($target.Image)``"
    if ($env:GITHUB_STEP_SUMMARY) { Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value $message }
    Write-Host $message
}
if ($PreflightOnly) { return }

$payload = New-TemporaryFile
try {
    foreach ($target in $targets) {
        $desired = "DOCKER|$($target.Image)"
        if ($target.Previous -ceq $desired) { continue }
        @{ properties = @{ linuxFxVersion = $desired } } | ConvertTo-Json -Compress |
            Set-Content -LiteralPath $payload.FullName
        az rest --method patch --url $target.Uri --body "@$($payload.FullName)" `
            --subscription $Subscription --output none --only-show-errors
        if ($LASTEXITCODE -ne 0 -or (Read-Image $target.Uri) -cne $desired) {
            throw "Could not verify the $($target.Repository) update. Check both images; no automatic rollback."
        }
    }

    foreach ($path in '/health/live', '/sign-in', '/health/ready') {
        $format = if ($path -eq '/health/live') { '%{http_code} %{header_json}' } else { '%{http_code}' }
        $passed = $false
        foreach ($attempt in 1..18) {
            $result = (& curl --silent --max-time 10 --output $payload.FullName --write-out $format `
                --header 'Cache-Control: no-cache' "$origin$path") -join "`n"
            if ($LASTEXITCODE -ne 0) { $result = '000' }
            $code, $headers = $result -split ' ', 2
            if ($code -eq '200' -and $path -eq '/health/live') {
                $builds = $headers | ConvertFrom-Json -AsHashtable
                $passed = ($builds['x-backend-build'] -join ',') -ceq $BuildId -and
                    ($builds['x-frontend-build'] -join ',') -ceq $BuildId
            }
            elseif ($code -eq '200' -and
                ($path -ne '/health/ready' -or (Get-Content -Raw -LiteralPath $payload.FullName).Trim() -ceq 'Healthy')) {
                $passed = $true
            }
            if ($passed) { break }
            if ($attempt -lt 18) { Start-Sleep -Seconds 10 }
        }
        if (!$passed) { throw "Hosted smoke failed: $origin$path (last HTTP status: $code). Verify both serving images and database compatibility." }
        Write-Host "HTTP 200: $origin$path"
    }
    foreach ($target in $targets) {
        if ((Read-Image $target.Uri) -cne "DOCKER|$($target.Image)") {
            throw "The $($target.Repository) image changed during hosted verification."
        }
    }
}
finally {
    Remove-Item -LiteralPath $payload.FullName
}
