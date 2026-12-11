#requires -Version 7.5
[CmdletBinding()]
param(
    [switch]$Trust,
    [string]$OutputDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts\https')
)
$ErrorActionPreference = 'Stop'
$directory = $OutputDirectory
$certificatePath = Join-Path $directory 'localhost.pem'
$keyPath = Join-Path $directory 'localhost-key.pem'
New-Item -ItemType Directory -Path $directory -Force | Out-Null
if ((Test-Path $certificatePath) -ne (Test-Path $keyPath)) {
    throw 'The local HTTPS certificate/key pair is incomplete. Restore the matching pair before continuing.'
}
if (!(Test-Path $certificatePath)) {
    $rsa = [System.Security.Cryptography.RSA]::Create(2048)
    try {
        $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
            'CN=Building Operations Local Development', $rsa, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
            [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $san = [System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
        $san.AddDnsName('localhost')
        $san.AddDnsName('backend')
        $san.AddIpAddress([System.Net.IPAddress]::Loopback)
        $san.AddIpAddress([System.Net.IPAddress]::IPv6Loopback)
        $request.CertificateExtensions.Add($san.Build())
        $request.CertificateExtensions.Add([System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($false, $false, 0, $true))
        $usages = [System.Security.Cryptography.OidCollection]::new()
        $null = $usages.Add([System.Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.1'))
        $request.CertificateExtensions.Add([System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($usages, $true))
        $certificate = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddMinutes(-5), [DateTimeOffset]::UtcNow.AddDays(180))
        try {
            [IO.File]::WriteAllText($keyPath, $rsa.ExportPkcs8PrivateKeyPem())
            [IO.File]::WriteAllText($certificatePath, $certificate.ExportCertificatePem())
        } finally { $certificate.Dispose() }
    } finally { $rsa.Dispose() }
}
$publicCertificate = [System.Security.Cryptography.X509Certificates.X509CertificateLoader]::LoadCertificateFromFile($certificatePath)
try {
    if ($publicCertificate.NotAfter -le [DateTime]::UtcNow.AddDays(1)) { throw 'The local HTTPS certificate is expired or expires within one day.' }
    if ($Trust) {
        if (!$IsWindows) { throw 'Automatic trust is Windows-only. Trust localhost.pem through your operating system before opening the app.' }
        $store = [System.Security.Cryptography.X509Certificates.X509Store]::new('Root', 'CurrentUser')
        try {
            $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
            $store.Add($publicCertificate)
        } finally { $store.Dispose() }
    }
} finally { $publicCertificate.Dispose() }
Write-Host "Local frontend HTTPS certificate ready in $directory. Keep the private key local; never commit it."
