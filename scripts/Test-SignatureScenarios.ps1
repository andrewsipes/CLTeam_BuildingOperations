#requires -Version 7.5
[CmdletBinding()]
param(
    [Parameter(Mandatory)][uri]$BaseUrl,
    [string]$ReferenceDate = $env:DEMO_REFERENCE_DATE,
    [switch]$Replay
)
$ErrorActionPreference = 'Stop'
if ($BaseUrl.Scheme -ne 'http' -or $BaseUrl.Host -ne 'localhost') {
    throw 'Run signature scenarios against a disposable HTTP stack on localhost.'
}
if ([string]::IsNullOrWhiteSpace($env:DEMO_PASSWORD)) { throw 'Supply DEMO_PASSWORD from private configuration.' }
$curl = (Get-Command curl -CommandType Application -TotalCount 1).Source
$scratch = [IO.Directory]::CreateTempSubdirectory('buildingops-signature-').FullName
$origin = $BaseUrl.GetLeftPart([UriPartial]::Authority)

function Invoke-Api($Session, [string]$Method, [string]$Path, $Body = $null, [int[]]$Expected = @(200), [string]$UploadFile) {
    $arguments = @('--silent', '--show-error', '--max-time', '30', '--noproxy', 'localhost',
        '--cookie', $Session.Cookies, '--cookie-jar', $Session.Cookies,
        '--request', $Method, '--header', "Origin: $origin",
        '--write-out', "`n%{http_code}", "$origin/api/v1/$Path")
    if ($Session.Token) { $arguments += @('--header', "X-CSRF-TOKEN: $($Session.Token)") }
    if ($UploadFile) {
        $arguments += @('--form', "file=@$UploadFile;type=image/png")
        $output = & $curl @arguments
    } elseif ($null -ne $Body) {
        $arguments += @('--header', 'Content-Type: application/json', '--data-binary', '@-')
        $output = ($Body | ConvertTo-Json -Depth 20 -Compress) | & $curl @arguments
    } else { $output = & $curl @arguments }
    if ($LASTEXITCODE -ne 0) { throw "Transport failure: $Method $Path" }
    $lines = @($output)
    $status = [int]$lines[-1]
    if ($status -notin $Expected) {
        throw "Unexpected HTTP $status for $Method $Path. Response: $($lines[0..($lines.Count - 2)] -join '')"
    }
    if ($lines.Count -gt 1) {
        $text = $lines[0..($lines.Count - 2)] -join "`n"
        if ($text.Trim()) { return $text | ConvertFrom-Json }
    }
}

function Sign-In([string]$Name, [string]$Role) {
    $session = @{ Cookies = (Join-Path $scratch "$Name.cookies"); Token = $null }
    $session.Token = (Invoke-Api $session GET 'auth/csrf').token
    $null = Invoke-Api $session POST 'auth/login' @{ userName = $Name; password = $env:DEMO_PASSWORD }
    $session.Token = (Invoke-Api $session GET 'auth/csrf').token
    $me = Invoke-Api $session GET 'me'
    if ($Role -notin $me.roles.role) { throw "$Name does not have the expected $Role role." }
    $session.Id = $me.id
    return $session
}

function Read-Notifications($Session) {
    $page = 1
    do {
        $result = Invoke-Api $Session GET "notifications?page=$page&pageSize=100"
        foreach ($notification in $result.items) {
            if ($notification.userAccountId -ne $Session.Id) { throw 'Notifications crossed an account boundary.' }
            $notification
        }
        $page++
    } while (($page - 1) * $result.pageSize -lt $result.total)
}

function Assert-DeliveredNotifications([object[]]$Expectations) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $notifications = @{}
        foreach ($expectation in $Expectations) {
            $id = $expectation.Session.Id
            if (!$notifications.ContainsKey($id)) { $notifications[$id] = @(Read-Notifications $expectation.Session) }
        }
        $pending = @($Expectations | Where-Object {
            $expectation = $_
            @($notifications[$expectation.Session.Id] | Where-Object {
                $_.resourceId -eq $expectation.ResourceId -and $_.kind -eq $expectation.Kind
            }).Count -lt $expectation.Minimum
        })
        if ($pending.Count -eq 0) { return }
        Start-Sleep -Seconds 2
    } while ($timer.Elapsed.TotalSeconds -lt 90)
    throw "Normal background delivery did not produce the expected notifications: $($pending.Kind -join ', ')."
}

try {
    $ana = Sign-In ana Resident
    $mihai = Sign-In mihai BuildingManager
    $ioana = Sign-In ioana Technician
    $radu = Sign-In radu Administrator
    $building = '53000000-0000-0000-0000-000000000001'
    $unit = '53000000-0000-0000-0000-0000000003f8'
    $properties = Invoke-Api $radu GET 'buildings?pageSize=100'
    if (!($properties.items | Where-Object { $_.id -eq $building -and $_.name -eq 'Aurora Residence' })) {
        throw 'Aurora Residence is missing.'
    }
    $map = Invoke-Api $ana GET "buildings/$building/map"
    $apartment = $map.units | Where-Object { $_.id -eq $unit -and $_.number -eq '4B' }
    if (!$apartment -or !($map.floors | Where-Object { $_.id -eq $apartment.floorId -and $_.number -eq 4 })) {
        throw 'Apartment 4B must be on floor 4.'
    }
    $work = Invoke-Api $ana POST 'work-orders' @{
        unitId = $unit; title = 'Signature replay: apartment leak'; description = 'Synthetic kitchen pipe leak in Aurora 4B.'
    } -Expected @(201)
    $path = "work-orders/$($work.id)"
    $photo = Join-Path $scratch 'synthetic-leak.png'
    $photoBytes = [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Wl6vVkAAAAASUVORK5CYII=')
    [IO.File]::WriteAllBytes($photo, $photoBytes)
    $attachment = Invoke-Api $ana POST "$path/attachments" -UploadFile $photo -Expected @(201)
    $download = Join-Path $scratch 'downloaded-leak.png'
    $typeAndStatus = & $curl --silent --show-error --max-time 30 --noproxy localhost `
        --cookie $ana.Cookies --output $download --write-out '%{content_type}|%{http_code}' `
        "$origin/api/v1/$path/attachments/$($attachment.id)"
    if ($LASTEXITCODE -ne 0 -or $typeAndStatus -ne 'image/png|200' -or
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($download)) -ne [Convert]::ToBase64String($photoBytes)) {
        throw 'The leak photo did not round-trip unchanged through the authorized endpoint.'
    }
    $map = Invoke-Api $ana GET "buildings/$building/map"
    if ($unit -notin $map.openWorkOrderUnitIds) { throw 'The active leak apartment has no map marker.' }
    $work = Invoke-Api $mihai POST "$path/transitions" @{ status = 'Triaged'; version = $work.version }
    $work = Invoke-Api $mihai PUT "$path/priority" @{ priority = 'High'; version = $work.version }
    $work = Invoke-Api $mihai PUT "$path/assignment" @{ technicianId = $ioana.Id; version = $work.version }
    if ($work.status -ne 'Assigned') { throw 'Assignment did not advance the repair.' }
    $work = Invoke-Api $ioana POST "$path/transitions" @{ status = 'InProgress'; version = $work.version }
    $null = Invoke-Api $ioana POST "$path/internal-notes" @{ text = 'Synthetic staff-only pipe inspection.' } -Expected @(201)
    $null = Invoke-Api $ana GET "$path/internal-notes" -Expected @(403)
    $null = Invoke-Api $ioana POST "$path/comments" @{ text = 'Synthetic repair completed; please confirm.' } -Expected @(201)
    $work = Invoke-Api $ioana POST "$path/transitions" @{ status = 'Resolved'; version = $work.version }
    $work = Invoke-Api $ana POST "$path/transitions" @{ status = 'Closed'; version = $work.version }
    $detail = Invoke-Api $ana GET $path
    if ($work.status -ne 'Closed' -or $detail.history.Count -lt 6 -or
        $attachment.id -notin $detail.attachments.id -or
        ($detail | ConvertTo-Json -Depth 20) -match 'staff-only') { throw 'Leak history or note privacy failed.' }
    $notifications = @(
        @{ Session = $mihai; Kind = 'work_order.submitted'; ResourceId = $work.id; Minimum = 1 }
        @{ Session = $ioana; Kind = 'work_order.assigned'; ResourceId = $work.id; Minimum = 1 }
        @{ Session = $ana; Kind = 'work_order.updated'; ResourceId = $work.id; Minimum = 5 }
    )

    $date = if ($ReferenceDate) { [datetime]::ParseExact($ReferenceDate, 'yyyy-MM-dd', [cultureinfo]::InvariantCulture) } else { [datetime]::UtcNow }
    $month = [datetime]::new($date.Year, $date.Month, 1)
    $request = @{
        buildingId = $building; from = $month.AddMonths(-1).ToString('yyyy-MM-dd')
        until = $month.ToString('yyyy-MM-dd'); dueDate = $month.AddDays(14).ToString('yyyy-MM-dd')
        sharedCost = 300; allocation = 'Equal'
    }
    $preview = @(Invoke-Api $mihai POST 'billing-runs/preview' $request)
    if ($preview.Count -ne 30) { throw 'Month-end preview must include all 30 Aurora units.' }
    foreach ($item in $preview) {
        $sum = ($item.lines | Measure-Object amount -Sum).Sum
        if ([decimal]$sum -ne [decimal]$item.total) { throw 'Preview lines do not reconcile.' }
    }
    $request.expectedFingerprints = @($preview.fingerprint)
    $run = Invoke-Api $mihai POST 'billing-runs' $request -Expected $(if ($Replay) { 200 } else { 201 })
    $retry = Invoke-Api $mihai POST 'billing-runs' $request
    if ($retry.id -ne $run.id -or !$retry.replayed) { throw 'Billing issue retry created a duplicate.' }
    $statements = Invoke-Api $ana GET "statements?buildingId=$building&pageSize=100"
    $statement = @($statements.items | Where-Object { $_.billingRunId -eq $run.id })
    if ($statement.Count -ne 1 -or $statement[0].unitId -ne $unit) { throw 'Ana must see only her Aurora 4B statement for the new run.' }
    $payment = @{ idempotencyKey = $statement[0].id; amount = $statement[0].total }
    $null = Invoke-Api $ana POST "statements/$($statement[0].id)/simulated-payments" $payment -Expected $(if ($Replay) { 200 } else { 201 })
    $null = Invoke-Api $ana POST "statements/$($statement[0].id)/simulated-payments" $payment
    $paid = Invoke-Api $ana GET "statements/$($statement[0].id)"
    if ([decimal]$paid.paid -ne [decimal]$statement[0].total) { throw 'Simulated payment retry was not idempotent.' }
    $notifications += @(
        @{ Session = $ana; Kind = 'statement.issued'; ResourceId = $statement[0].id; Minimum = 1 }
        @{ Session = $ana; Kind = 'payment.recorded'; ResourceId = $statement[0].id; Minimum = 1 }
    )
    Assert-DeliveredNotifications $notifications
    Write-Host 'PASS Scenario A: Aurora 4B/floor 4; leak photo round-trip and active map marker; manager/technician/resident lifecycle and delivered notifications; private notes stay private.'
    Write-Host 'PASS Scenario B: Mihai previews and issues month-end billing; Ana views and pays 4B statement; issue/payment retries are idempotent.'
}
finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force
}
