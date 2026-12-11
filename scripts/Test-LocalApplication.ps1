#requires -Version 7.0
[CmdletBinding()]
param(
    [uri]$BaseUrl = 'http://localhost:8090',
    [pscredential]$Credential
)
$ErrorActionPreference = 'Stop'
if (-not $BaseUrl.IsLoopback -or $BaseUrl.Scheme -notin @('http', 'https')) {
    throw 'This local-password check requires an HTTP(S) loopback address.'
}
if (-not $Credential) {
    $Credential = Get-Credential -UserName 'admin' -Message 'Local Building Operations administrator'
}
$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession
$manualCookies = @{}
$manualCookieMode = $BaseUrl.Scheme -eq 'http'
function Request([string]$Path, [string]$Method = 'GET', $Body = $null, [hashtable]$Headers = @{}, [int]$Expected = 200) {
    $requestHeaders = @{}
    foreach ($name in $Headers.Keys) { $requestHeaders[$name] = $Headers[$name] }
    if ($manualCookieMode -and $manualCookies.Count -gt 0) {
        $requestHeaders.Cookie = ($manualCookies.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join '; '
    }
    $options = @{
        Uri = [uri]::new($BaseUrl, $Path)
        Method = $Method
        Headers = $requestHeaders
        SkipHttpErrorCheck = $true
        TimeoutSec = 20
    }
    if (-not $manualCookieMode) { $options.WebSession = $session }
    if ($null -ne $Body) {
        $options.Body = $Body | ConvertTo-Json -Depth 8 -Compress
        $options.ContentType = 'application/json'
    }
    $response = Invoke-WebRequest @options
    if ([int]$response.StatusCode -ne $Expected) {
        throw "$Method $Path returned $($response.StatusCode), expected $Expected. Check the API logs."
    }
    if ($manualCookieMode) {
        foreach ($setCookie in @($response.Headers['Set-Cookie'])) {
            $pair = ($setCookie -split ';', 2)[0]
            $separator = $pair.IndexOf('=')
            if ($separator -lt 1) { continue }
            $name = $pair.Substring(0, $separator)
            $value = $pair.Substring($separator + 1)
            if ($setCookie -match '(?i)(?:^|;)\s*Max-Age=0(?:;|$)') { $manualCookies.Remove($name) }
            else { $manualCookies[$name] = $value }
        }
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
$sessionSetCookie = @($login.Headers['Set-Cookie']) | Where-Object { $_ -match '^__Host-buildingops\.session=' } | Select-Object -First 1
if (!$sessionSetCookie -or $sessionSetCookie -notmatch '(?i)(?:^|;)\s*HttpOnly(?:;|$)' -or
    $sessionSetCookie -notmatch '(?i)(?:^|;)\s*Secure(?:;|$)' -or $sessionSetCookie -notmatch '(?i)(?:^|;)\s*Path=/(?:;|$)') {
    throw 'The session cookie does not meet the HttpOnly/Secure/host-path requirements.'
}
if (($login.Headers['Set-Cookie'] -join ';') -notmatch '(?i)samesite=strict') { throw 'SameSite=Strict was not set.' }
$sessionCookie = $manualCookies['__Host-buildingops.session']
if (-not $manualCookieMode) {
    $cookie = $session.Cookies.GetCookies($BaseUrl) | Where-Object Name -eq '__Host-buildingops.session' | Select-Object -First 1
    $sessionCookie = $cookie.Value
}
if (-not $sessionCookie) { throw 'The authenticated session cookie was not set.' }
$deadline = [DateTimeOffset]::MinValue
if (![DateTimeOffset]::TryParse(($login.Headers['X-Session-Expires-At'] | Select-Object -First 1), [ref]$deadline)) {
    throw 'The server did not return a session expiration deadline.'
}
$replayCookie = "__Host-buildingops.session=$sessionCookie"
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
