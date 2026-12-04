#requires -Version 7.0
[CmdletBinding()]
param(
    [uri]$BaseUrl = 'https://localhost:8090',
    [pscredential]$Credential
)
$ErrorActionPreference = 'Stop'
if (-not $BaseUrl.IsLoopback -or $BaseUrl.Scheme -ne 'https') {
    throw 'This local-password check requires a trusted HTTPS loopback address.'
}
if (-not $Credential) {
    $Credential = Get-Credential -UserName 'admin' -Message 'Local Building Operations administrator'
}
$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession
function Request([string]$Path, [string]$Method = 'GET', $Body = $null, [hashtable]$Headers = @{}, [int]$Expected = 200) {
    $options = @{
        Uri = [uri]::new($BaseUrl, $Path)
        Method = $Method
        WebSession = $session
        Headers = $Headers
        SkipHttpErrorCheck = $true
        TimeoutSec = 20
    }
    if ($null -ne $Body) {
        $options.Body = $Body | ConvertTo-Json -Depth 8 -Compress
        $options.ContentType = 'application/json'
    }
    $response = Invoke-WebRequest @options
    if ([int]$response.StatusCode -ne $Expected) {
        throw "$Method $Path returned $($response.StatusCode), expected $Expected. Check the API logs."
    }
    return $response
}
$page = Request '/'
if ($page.Content -notmatch 'Building Operations') { throw 'Application HTML was not served.' }
foreach ($asset in [regex]::Matches($page.Content, 'src="([^"]+\.js)"')) {
    $null = Request $asset.Groups[1].Value
}
$null = Request '/health/ready'
$configuration = (Request '/config.json').Content | ConvertFrom-Json
if ($configuration.mode -ne 'Local') { throw 'The application is not configured for Local authentication.' }
$null = Request '/api/v1/me' -Expected 401
$csrf = (Request '/api/v1/auth/csrf').Content | ConvertFrom-Json
$login = Request '/api/v1/auth/login' -Method POST -Body @{
    userName = $Credential.UserName
    password = $Credential.GetNetworkCredential().Password
} -Headers @{ 'X-CSRF-TOKEN' = $csrf.token }
$cookies = $session.Cookies.GetCookies($BaseUrl)
$cookie = $cookies | Where-Object Name -eq '__Host-buildingops.session' | Select-Object -First 1
if (!$cookie -or !$cookie.HttpOnly -or !$cookie.Secure -or $cookie.Path -ne '/') {
    throw 'The session cookie does not meet the HttpOnly/Secure/host-path requirements.'
}
if (($login.Headers['Set-Cookie'] -join ';') -notmatch '(?i)samesite=strict') { throw 'SameSite=Strict was not set.' }
$deadline = [DateTimeOffset]::MinValue
if (![DateTimeOffset]::TryParse(($login.Headers['X-Session-Expires-At'] | Select-Object -First 1), [ref]$deadline)) {
    throw 'The server did not return a session expiration deadline.'
}
$replayCookie = "$($cookie.Name)=$($cookie.Value)"
$profile = (Request '/api/v1/me').Content | ConvertFrom-Json
if (-not ($profile.roles | Where-Object role -eq 'Administrator')) { throw 'The signed-in account is not an administrator.' }
$buildings = (Request '/api/v1/buildings').Content | ConvertFrom-Json
if ($buildings.items.Count -lt 1) { throw 'No properties found. Initialize the synthetic seed or create a building.' }
$buildingId = $buildings.items[0].id
$null = Request "/api/v1/buildings/$buildingId/map"
$null = Request "/api/v1/dashboard?buildingId=$buildingId"
$null = Request '/openapi/v1.json'
$null = Request '/api/v1/auth/logout' -Method POST -Expected 400
$csrf = (Request '/api/v1/auth/csrf').Content | ConvertFrom-Json
$null = Request '/api/v1/auth/logout' -Method POST -Headers @{ 'X-CSRF-TOKEN' = $csrf.token } -Expected 204
$null = Request '/api/v1/me' -Expected 401
$replay = Invoke-WebRequest -Uri ([uri]::new($BaseUrl, '/api/v1/me')) -Headers @{ Cookie = $replayCookie } -SkipHttpErrorCheck -TimeoutSec 20
if ($replay.StatusCode -ne 401) { throw 'A copied session cookie remained usable after logout.' }
Write-Host "PASS: application assets, SQL health, secure administrator login, $($buildings.items.Count) properties, map, dashboard, OpenAPI, CSRF, expiration deadline, and logout cookie-replay rejection."
