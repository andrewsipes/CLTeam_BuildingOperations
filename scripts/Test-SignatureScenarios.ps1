#requires -Version 7.5
[CmdletBinding()]
param([Parameter(Mandatory)][uri]$BaseUrl)

$ErrorActionPreference = 'Stop'
if ($BaseUrl.Scheme -ne 'http' -or $BaseUrl.Host -ne 'localhost' -or $BaseUrl.AbsolutePath -ne '/' -or
    $BaseUrl.UserInfo -or $BaseUrl.Query -or $BaseUrl.Fragment) {
    throw 'Run signature scenarios against a disposable HTTP stack on localhost.'
}
foreach ($name in @('DEMO_PASSWORD', 'DEMO_REFERENCE_DATE')) {
    if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($name))) {
        throw "Supply $name from the disposable PX-08 seed configuration."
    }
}
$oldBaseUrl = $env:SIGNATURE_BASE_URL
$env:SIGNATURE_BASE_URL = $BaseUrl.GetLeftPart([UriPartial]::Authority)
Push-Location (Join-Path (Split-Path $PSScriptRoot -Parent) 'frontend')
try {
    & npm run test:e2e
    if ($LASTEXITCODE -ne 0) { throw "Browser signature scenarios failed ($LASTEXITCODE)." }
}
finally {
    Pop-Location
    $env:SIGNATURE_BASE_URL = $oldBaseUrl
}
