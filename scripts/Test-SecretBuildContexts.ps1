param()

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
& (Join-Path $PSScriptRoot 'Assert-RancherEngine.ps1') -AllowCiEngine
$scratch = [IO.Directory]::CreateTempSubdirectory('buildingops-secret-context-').FullName
$blocked = @('.env', '.env.local', '.env.production', '.npmrc', 'private.pem',
    'private.key', 'private.pfx', 'private.p12', 'credentials.dpapi.json', '.git/config')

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
}
finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force
}
