#requires -Version 7.5
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'These tests require real Windows CurrentUser DPAPI; do not skip them on a non-Windows runner.' }
Import-Module (Join-Path $PSScriptRoot 'LocalSecrets.psm1') -Force
$scratch = [IO.Directory]::CreateTempSubdirectory('buildingops-dpapi-test-').FullName
$project = 'buildingops-dpapi-fixture'
$path = Join-Path $scratch 'credentials.dpapi.json'
$names = @('MSSQL_SA_PASSWORD', 'MSSQL_APP_PASSWORD', 'DEMO_PASSWORD', 'LOCAL_ADMIN_PASSWORD')
$secrets = @{}
$original = @{}
$passed = 0

function Assert-True([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw $Message }
}
function Assert-Rejection([scriptblock]$Operation) {
    $rejected = $false
    try { & $Operation | Out-Null } catch { $rejected = $true }
    Assert-True $rejected 'An invalid secret-store operation unexpectedly succeeded.'
}

try {
    foreach ($name in $names) {
        $original[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        $secrets[$name] = 'Fixture!' + [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    }
    Write-LocalSecretStore -Path $path -ProjectName $project -Secrets $secrets
    $read = Read-LocalSecretStore -Path $path -ProjectName $project
    foreach ($name in $names) {
        Assert-True ($read[$name] -ceq $secrets[$name]) 'DPAPI round-trip did not preserve the exact credential.'
        Assert-True (![IO.File]::ReadAllText($path).Contains($secrets[$name])) 'The store contains a plaintext credential.'
    }
    $acl = [IO.FileSystemAclExtensions]::GetAccessControl([IO.FileInfo]::new($path))
    $rules = @($acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]))
    Assert-True ($acl.AreAccessRulesProtected -and $rules.Count -eq 1) 'The store must have an explicit, non-inherited owner-only ACL.'
    Assert-True ($rules[0].IdentityReference -eq [Security.Principal.WindowsIdentity]::GetCurrent().User) 'The store ACL grants another identity access.'
    $passed++

    Assert-Rejection { Write-LocalSecretStore -Path $path -ProjectName $project -Secrets $secrets }
    Assert-Rejection { Read-LocalSecretStore -Path $path -ProjectName 'a-different-project' }
    $passed += 2
    $damaged = Join-Path $scratch 'damaged.dpapi.json'
    $document = [IO.File]::ReadAllText($path) | ConvertFrom-Json
    $bytes = [Convert]::FromBase64String($document.ciphertext)
    $bytes[$bytes.Length - 1] = $bytes[$bytes.Length - 1] -bxor 1
    $document.ciphertext = [Convert]::ToBase64String($bytes)
    $document | ConvertTo-Json | Set-Content -LiteralPath $damaged
    Assert-Rejection { Read-LocalSecretStore -Path $damaged -ProjectName $project }
    $passed++

    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, [NullString]::Value, 'Process') }
    Invoke-WithLocalSecretStore -Path $path -ProjectName $project -Required -Operation { }
    foreach ($name in $names) {
        Assert-True (![Environment]::GetEnvironmentVariables('Process').Contains($name)) 'Cleanup converted an absent environment variable into an empty override.'
    }
    $passed++
    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, 'previous-process-value', 'Process') }
    $observed = @(Invoke-WithLocalSecretStore -Path $path -ProjectName $project -Required -Operation {
        foreach ($name in $names) { [Environment]::GetEnvironmentVariable($name, 'Process') -ceq $secrets[$name] }
    })
    Assert-True ($observed.Count -eq 4 -and $false -notin $observed) 'Protected credentials were not injected into the child-operation environment.'
    foreach ($name in $names) {
        Assert-True ([Environment]::GetEnvironmentVariable($name, 'Process') -ceq 'previous-process-value') 'Success leaked an injected credential into the caller.'
    }
    $passed++
    Assert-Rejection {
        Invoke-WithLocalSecretStore -Path $path -ProjectName $project -Required -Operation { throw 'Synthetic deployment failure.' }
    }
    foreach ($name in $names) {
        Assert-True ([Environment]::GetEnvironmentVariable($name, 'Process') -ceq 'previous-process-value') 'Failure leaked an injected credential into the caller.'
    }
    $passed++

    Assert-Rejection {
        Invoke-WithLocalSecretStore -Path (Join-Path $scratch 'missing.json') -ProjectName $project -Required -Operation { 'Must not run' }
    }
    Assert-Rejection {
        Invoke-WithLocalSecretStore -Path $damaged -ProjectName $project -Operation { 'Must not fall back' }
    }
    $passed += 2

    $generatedPath = Join-Path $scratch 'generated.dpapi.json'
    & (Join-Path $PSScriptRoot 'Initialize-LocalSecrets.ps1') -ProjectName $project -StorePath $generatedPath -Generate
    $generated = Read-LocalSecretStore -Path $generatedPath -ProjectName $project
    foreach ($name in $names) { Assert-True ($generated[$name].Length -ge 32) 'Fresh generated credentials are too short.' }
    $passed++

    $envFile = Join-Path $scratch '.env'
    $lines = @('# Synthetic import fixture; never the developer .env.', 'AUTH_MODE=Local', 'DEMO_RANDOM_SEED=42')
    foreach ($name in $names) { $lines += "$name='$($secrets[$name])'" }
    [IO.File]::WriteAllLines($envFile, $lines)
    $importedPath = Join-Path $scratch 'imported.dpapi.json'
    & (Join-Path $PSScriptRoot 'Initialize-LocalSecrets.ps1') -ProjectName $project -StorePath $importedPath -ImportDotEnv -EnvFile $envFile
    $imported = Read-LocalSecretStore -Path $importedPath -ProjectName $project
    $clean = [IO.File]::ReadAllText($envFile)
    foreach ($name in $names) {
        Assert-True ($imported[$name] -ceq $secrets[$name]) 'Import changed an existing credential.'
        Assert-True (!$clean.Contains($secrets[$name])) 'Import left a credential in the plaintext fixture.'
        Assert-True ($clean.Contains("$name=")) 'Import removed a configuration key instead of clearing its value.'
    }
    Assert-True ($clean.Contains('DEMO_RANDOM_SEED=42')) 'Import changed unrelated configuration.'
    foreach ($name in $names) {
        Assert-True ([Environment]::GetEnvironmentVariable($name, 'Process') -ceq 'previous-process-value') 'Import failed to restore the previous process environment.'
    }
    $passed++

    [IO.File]::WriteAllLines($envFile, @('MSSQL_SA_PASSWORD=', 'DEMO_RANDOM_SEED=42'))
    $before = [IO.File]::ReadAllText($envFile)
    Assert-Rejection {
        & (Join-Path $PSScriptRoot 'Initialize-LocalSecrets.ps1') -ProjectName $project -StorePath (Join-Path $scratch 'missing-values.json') -ImportDotEnv -EnvFile $envFile
    }
    Assert-True ([IO.File]::ReadAllText($envFile) -ceq $before) 'Failed import changed the source file.'
    Assert-True (!(Test-Path -LiteralPath (Join-Path $scratch 'missing-values.json'))) 'Failed import created an incomplete store.'
    $passed++

    $fixtureScripts = [IO.Directory]::CreateDirectory((Join-Path $scratch 'scripts')).FullName
    foreach ($file in @('Deploy-Rancher.ps1', 'LocalSecrets.psm1')) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination (Join-Path $fixtureScripts $file)
    }
    [IO.File]::WriteAllText($envFile, 'AUTH_MODE=Local')
    [IO.File]::WriteAllText((Join-Path $fixtureScripts 'Assert-RancherEngine.ps1'), "throw 'Synthetic engine preflight failure.'")
    $message = ''
    try { & (Join-Path $fixtureScripts 'Deploy-Rancher.ps1') -ProjectName $project -SecretStorePath $path }
    catch { $message = $_.Exception.Message }
    Assert-True ($message -ceq 'Synthetic engine preflight failure.') "The real launcher did not reach its guarded deployment inside the protected environment: $message"
    foreach ($name in $names) {
        Assert-True ([Environment]::GetEnvironmentVariable($name, 'Process') -ceq 'previous-process-value') 'The real launcher leaked credentials after a preflight failure.'
    }
    $passed++
    [IO.File]::WriteAllText((Join-Path $fixtureScripts 'Assert-RancherEngine.ps1'), '')
    $https = [IO.Directory]::CreateDirectory((Join-Path $scratch 'artifacts\https')).FullName
    foreach ($file in @('localhost.pem', 'localhost-key.pem')) {
        [IO.File]::WriteAllText((Join-Path $https $file), 'Synthetic launcher wiring fixture; not a certificate.')
    }
    $calls = [Collections.Generic.List[string]]::new()
    function docker {
        if ([Environment]::GetEnvironmentVariable('MSSQL_APP_PASSWORD', 'Process') -cne $secrets.MSSQL_APP_PASSWORD) {
            throw 'The launcher did not supply the protected SQL application credential.'
        }
        $calls.Add(($args -join ' '))
        $global:LASTEXITCODE = 0
        if (($args -join ' ') -match 'config --format json$') {
            @{ services = @{ frontend = @{ environment = @{ TLS_CERT_FILE = $fixtureTlsCertificate } } } } |
                ConvertTo-Json -Depth 5 -Compress
        }
    }
    function Invoke-WebRequest {
        param([uri]$Uri, [switch]$UseBasicParsing, [int]$TimeoutSec)
        Assert-True ($Uri.AbsoluteUri -ceq "${fixtureScheme}://localhost:8090/health/ready") "The launcher used the wrong frontend readiness scheme: $Uri (expected $fixtureScheme)."
        @{ StatusCode = 200 }
    }
    foreach ($fixtureScheme in @('http', 'https')) {
        $fixtureTlsCertificate = if ($fixtureScheme -eq 'https') { '/certs/localhost.pem' } else { '' }
        $calls.Clear()
        & (Join-Path $fixtureScripts 'Deploy-Rancher.ps1') -ProjectName $project -SecretStorePath $path -Seed
        Assert-True ($calls.Count -eq 4) 'Expected Compose validation, startup, explicit seed, and resolved readiness configuration.'
        Assert-True ($calls[2] -match '--seed --exit') 'The encrypted-source startup lost the requested seed operation.'
        Assert-True ($calls[3] -match 'config --format json$') 'The launcher did not resolve frontend TLS configuration.'
        foreach ($name in $names) {
            Assert-True ([Environment]::GetEnvironmentVariable($name, 'Process') -ceq 'previous-process-value') 'The real launcher leaked credentials after successful startup.'
        }
        $passed++
    }
    Write-Host "PASS: $passed Windows DPAPI/import/launcher cases. Only disposable fixture credentials were used."
}
finally {
    foreach ($name in $original.Keys) {
        if ($null -eq $original[$name]) {
            [Environment]::SetEnvironmentVariable($name, [NullString]::Value, 'Process')
        } else {
            [Environment]::SetEnvironmentVariable($name, $original[$name], 'Process')
        }
    }
    Remove-Item -LiteralPath $scratch -Recurse -Force
}
