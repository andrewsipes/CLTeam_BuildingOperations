param()

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
& (Join-Path $PSScriptRoot 'Assert-RancherEngine.ps1') -AllowCiEngine
$scratch = [IO.Directory]::CreateTempSubdirectory('buildingops-secret-context-').FullName
$blocked = @('.env', '.env.local', '.env.production', '.npmrc', 'private.pem',
    'private.key', 'private.pfx', 'private.p12', 'credentials.dpapi.json', '.git/config')
$fixtureImages = [Collections.Generic.List[string]]::new()

try {
    foreach ($prefix in @('', 'nested/')) {
        foreach ($name in ($blocked | Where-Object { $_ -ne '.git/config' })) {
            & git -C $root check-ignore --no-index --quiet -- "$prefix$name"
            if ($LASTEXITCODE -ne 0) { throw "Git does not ignore secret-shaped path $prefix$name." }
        }
    }
    & git -C $root check-ignore --no-index --quiet -- '.env.example'
    if ($LASTEXITCODE -ne 1) { throw 'The public .env.example must remain eligible for version control.' }
    Write-Host 'PASS: Git excludes root and nested secret-shaped files; .env.example remains allowed.'
    foreach ($service in @('backend', 'frontend')) {
        $context = [IO.Directory]::CreateDirectory((Join-Path $scratch $service)).FullName
        $output = Join-Path $scratch "$service-output"
        Copy-Item -LiteralPath (Join-Path $root "$service/.dockerignore") -Destination $context
        [IO.File]::WriteAllText((Join-Path $context 'Dockerfile'), "FROM scratch`nCOPY . /`n")
        [IO.File]::WriteAllText((Join-Path $context 'allowed.txt'), 'Synthetic public build input.')
        foreach ($prefix in @('', 'nested/')) {
            foreach ($name in $blocked) {
                $path = Join-Path $context "$prefix$name"
                $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
                [IO.File]::WriteAllText($path, 'Synthetic exclusion fixture, not a credential.')
            }
        }
        & docker build --quiet --output "type=local,dest=$output" $context
        if ($LASTEXITCODE -ne 0) { throw "$service secret build-context probe failed." }
        if (!(Test-Path -LiteralPath (Join-Path $output 'allowed.txt'))) {
            throw "$service build-context probe excluded its positive control."
        }
        foreach ($prefix in @('', 'nested/')) {
            foreach ($name in $blocked) {
                if (Test-Path -LiteralPath (Join-Path $output "$prefix$name")) {
                    throw "$service build context admitted prohibited fixture $prefix$name."
                }
            }
        }
        Write-Host "PASS: $service excludes root and nested secret-shaped files; public build input remains."
    }
    $fixtureContext = [IO.Directory]::CreateDirectory((Join-Path $scratch 'image-fixtures')).FullName
    # Invalid key-shaped test text, never an actual key or application build input.
    $begin = '-----BEGIN ' + 'RSA PRIVATE KEY-----'
    $end = '-----END ' + 'RSA PRIVATE KEY-----'
    $marker = @($begin, 'SyntheticMarkerNotAValidPrivateKeyOrCredential', $end) -join "`n"
    [IO.File]::WriteAllText((Join-Path $fixtureContext 'marker.txt'), $marker)
    [IO.File]::WriteAllText((Join-Path $fixtureContext 'public.txt'), 'Synthetic public build input.')
    $baseTag = "buildingops-secret-fixture-$([Guid]::NewGuid().ToString('N'))"
    [IO.File]::WriteAllText((Join-Path $fixtureContext 'Dockerfile'),
        "FROM scratch`nCOPY marker.txt /marker.txt`nCMD [`"/fixture`"]`n")
    & docker build --quiet --tag $baseTag $fixtureContext | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Inherited-layer base fixture did not build.' }
    $fixtureImages.Add($baseTag)
    foreach ($kind in @('clean', 'filesystem', 'configuration', 'test-path', 'markdown',
            'examples', 'vendor', 'locales', 'usr-lib', 'node-modules', 'inherited-layer')) {
        $tag = "buildingops-secret-fixture-$([Guid]::NewGuid().ToString('N'))"
        $source = if ($kind -eq 'inherited-layer') { $baseTag } else { 'scratch' }
        $instruction = switch ($kind) {
            'clean' { 'LABEL validation=synthetic' }
            'filesystem' { 'COPY marker.txt /marker.txt' }
            'configuration' { 'ENV VALIDATION_ONLY="' + $marker.Replace("`n", '\n') + '"' }
            'test-path' { 'COPY marker.txt /app/public/test/marker.txt' }
            'markdown' { 'COPY marker.txt /app/public/marker.md' }
            'examples' { 'COPY marker.txt /app/public/examples/marker.txt' }
            'vendor' { 'COPY marker.txt /app/vendor/marker.txt' }
            'locales' { 'COPY marker.txt /app/public/locales/marker.txt' }
            'usr-lib' { 'COPY marker.txt /usr/lib/marker.txt' }
            'node-modules' { 'COPY marker.txt /app/node_modules/synthetic-package/marker.txt' }
            'inherited-layer' { 'COPY public.txt /public.txt' }
        }
        [IO.File]::WriteAllText((Join-Path $fixtureContext 'Dockerfile'), "FROM $source`n$instruction`n")
        & docker build --quiet --tag $tag $fixtureContext | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "$kind scanner fixture did not build." }
        $fixtureImages.Add($tag)
        $diagnostics = [Collections.Generic.List[object]]::new()
        $failure = ''
        try {
            & (Join-Path $PSScriptRoot 'Test-ImageSecrets.ps1') -Image $tag 6>&1 |
                ForEach-Object { $diagnostics.Add($_) }
        }
        catch { $failure = $_.Exception.Message }
        if ($kind -eq 'clean') {
            if ($failure) { throw 'Real scanner rejected a valid clean scratch image.' }
        } elseif ($failure -notlike 'Image contains a possible secret.*') {
            throw "Real scanner did not reject the $kind-only synthetic marker."
        }
        if (($diagnostics -join "`n").Contains($begin)) { throw 'Scanner gate printed a matched marker.' }
        Write-Host "PASS: real scanner $kind fixture is handled without match disclosure."
    }
}
finally {
    $cleanupFailed = $false
    for ($i = $fixtureImages.Count - 1; $i -ge 0; $i--) {
        $tag = $fixtureImages[$i]
        & docker image rm $tag | Out-Null
        if ($LASTEXITCODE -ne 0) { $cleanupFailed = $true }
    }
    Remove-Item -LiteralPath $scratch -Recurse -Force
    if ($cleanupFailed) { throw 'Could not remove a task-created synthetic scanner fixture image.' }
}
