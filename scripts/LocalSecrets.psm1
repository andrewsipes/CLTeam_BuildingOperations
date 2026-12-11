Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$secretNames = @('MSSQL_SA_PASSWORD', 'MSSQL_APP_PASSWORD', 'DEMO_PASSWORD', 'LOCAL_ADMIN_PASSWORD')

function Get-LocalSecretStorePath {
    param([ValidatePattern('^[a-z0-9][a-z0-9_-]*$')][string]$ProjectName = 'clteam-building-operations')
    if (!$IsWindows) { throw 'The local DPAPI secret store requires Windows. Use an approved platform secret store elsewhere.' }
    Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) "BuildingOperations\Secrets\$ProjectName\credentials.dpapi.json"
}

function Assert-LocalSecretValues {
    param([System.Collections.IDictionary]$Secrets)
    foreach ($key in $Secrets.Keys) {
        if ($key -notin $secretNames) { throw "Unsupported local secret name: $key" }
    }
    foreach ($name in $secretNames) {
        $minimum = switch ($name) {
            'MSSQL_SA_PASSWORD' { 8 }
            'MSSQL_APP_PASSWORD' { 16 }
            default { 12 }
        }
        $value = [string]$Secrets[$name]
        if ([string]::IsNullOrWhiteSpace($value) -or $value.Length -lt $minimum -or $value.Length -gt 128 -or $value -match '[\r\n\x00]') {
            throw "$name must contain $minimum-128 characters without line breaks or null characters in the encrypted store."
        }
    }
}

function Write-LocalSecretStore {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9_-]*$')][string]$ProjectName,
        [Parameter(Mandatory)][System.Collections.IDictionary]$Secrets
    )
    if (!$IsWindows) { throw 'The local DPAPI secret store requires Windows.' }
    Assert-LocalSecretValues $Secrets
    $path = [IO.Path]::GetFullPath($Path)
    if ([IO.File]::Exists($path)) { throw 'The encrypted store already exists. Refusing to replace existing database credentials.' }
    $entropy = [Text.Encoding]::UTF8.GetBytes("BuildingOperations.LocalSecrets.v1:$ProjectName")
    $plain = [Text.Encoding]::UTF8.GetBytes(($Secrets | ConvertTo-Json -Compress))
    try {
        $protected = [Security.Cryptography.ProtectedData]::Protect($plain, $entropy,
            [Security.Cryptography.DataProtectionScope]::CurrentUser)
    }
    finally { [Array]::Clear($plain, 0, $plain.Length) }
    $document = @{ version = 1; ciphertext = [Convert]::ToBase64String($protected) } | ConvertTo-Json -Compress
    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    $acl = [Security.AccessControl.FileSecurity]::new()
    $acl.SetAccessRuleProtection($true, $false)
    $owner = [Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl.SetOwner($owner)
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
        $owner, [Security.AccessControl.FileSystemRights]::FullControl, [Security.AccessControl.AccessControlType]::Allow))
    $file = [IO.FileSystemAclExtensions]::Create([IO.FileInfo]::new($path),
        [IO.FileMode]::CreateNew, [Security.AccessControl.FileSystemRights]::FullControl,
        [IO.FileShare]::None, 4096, [IO.FileOptions]::None, $acl)
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes($document)
        $file.Write($bytes, 0, $bytes.Length)
    }
    finally { $file.Dispose() }
}

function Read-LocalSecretStore {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9_-]*$')][string]$ProjectName
    )
    if (!$IsWindows) { throw 'The local DPAPI secret store requires Windows.' }
    $document = [IO.File]::ReadAllText([IO.Path]::GetFullPath($Path)) | ConvertFrom-Json
    if ($document.version -ne 1) { throw 'Unsupported encrypted local secret-store version.' }
    $entropy = [Text.Encoding]::UTF8.GetBytes("BuildingOperations.LocalSecrets.v1:$ProjectName")
    $plain = [Security.Cryptography.ProtectedData]::Unprotect(
        [Convert]::FromBase64String($document.ciphertext), $entropy,
        [Security.Cryptography.DataProtectionScope]::CurrentUser)
    try { $secrets = [Text.Encoding]::UTF8.GetString($plain) | ConvertFrom-Json -AsHashtable }
    finally { [Array]::Clear($plain, 0, $plain.Length) }
    Assert-LocalSecretValues $secrets
    return $secrets
}

function Invoke-WithLocalSecretStore {
    param(
        [string]$Path,
        [Parameter(Mandatory)][string]$ProjectName,
        [switch]$Required,
        [Parameter(Mandatory)][scriptblock]$Operation
    )
    $previous = @{}
    try {
        if ($Path -and (Test-Path -LiteralPath $Path)) {
            $secrets = Read-LocalSecretStore -Path $Path -ProjectName $ProjectName
            foreach ($name in $secretNames) {
                $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
                [Environment]::SetEnvironmentVariable($name, $secrets[$name], 'Process')
            }
        } elseif ($Required) {
            throw 'The encrypted local secret store is missing. Run scripts\Initialize-LocalSecrets.ps1 first.'
        }
        & $Operation
    }
    finally {
        foreach ($name in $previous.Keys) {
            if ($null -eq $previous[$name]) {
                [Environment]::SetEnvironmentVariable($name, [NullString]::Value, 'Process')
            } else {
                [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
            }
        }
    }
}

Export-ModuleMember -Function Get-LocalSecretStorePath, Write-LocalSecretStore, Read-LocalSecretStore, Invoke-WithLocalSecretStore
