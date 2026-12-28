<#
.SYNOPSIS
    Creates and installs a local Authenticode code-signing certificate for Revit SEP (RevitSep.Addin.dll)
    so Autodesk Revit trusts rebuilt SEP assemblies without showing "Безопасность — Надстройка без подписи".
#>
param(
    [string]$Subject = "CN=Revit SEP Local Publisher"
)

$ErrorActionPreference = "Stop"

Write-Host "=== Revit SEP Local Code-Signing Certificate Setup ===" -ForegroundColor Cyan

# 1. Reuse existing valid certificate or create a new 10-year SHA-256 Code Signing certificate
$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert -ErrorAction SilentlyContinue |
    Where-Object { $_.Subject -eq $Subject -and $_.NotAfter -gt (Get-Date).AddMonths(1) } |
    Sort-Object NotAfter -Descending |
    Select-Object -First 1

if (-not $cert) {
    Write-Host "Creating new self-signed Code Signing certificate ($Subject)..." -ForegroundColor Yellow
    $cert = New-SelfSignedCertificate `
        -Subject $Subject `
        -FriendlyName "Revit SEP Local Publisher" `
        -Type CodeSigningCert `
        -KeyAlgorithm RSA `
        -KeyLength 2048 `
        -HashAlgorithm SHA256 `
        -CertStoreLocation "Cert:\CurrentUser\My" `
        -NotAfter (Get-Date).AddYears(10)
    Write-Host "Created certificate: Thumbprint=$($cert.Thumbprint)" -ForegroundColor Green
} else {
    Write-Host "Found existing certificate: Thumbprint=$($cert.Thumbprint) (Valid until $($cert.NotAfter.ToString('yyyy-MM-dd')))" -ForegroundColor Green
}

# 2. Export public .cer (no private key)
$certDir = Join-Path $env:LocalAppData "RevitSEP\certs"
New-Item -ItemType Directory -Force -Path $certDir | Out-Null
$cerPath = Join-Path $certDir "RevitSepLocalPublisher.cer"
Export-Certificate -Cert $cert -FilePath $cerPath -Force | Out-Null
Write-Host "Exported public certificate -> $cerPath" -ForegroundColor Gray

# 3. Install into CurrentUser\TrustedPublisher
$inTrustedPub = Get-ChildItem Cert:\CurrentUser\TrustedPublisher -ErrorAction SilentlyContinue |
    Where-Object { $_.Thumbprint -eq $cert.Thumbprint }
if (-not $inTrustedPub) {
    Import-Certificate -FilePath $cerPath -CertStoreLocation Cert:\CurrentUser\TrustedPublisher | Out-Null
    Write-Host "Installed into CurrentUser\TrustedPublisher" -ForegroundColor Green
} else {
    Write-Host "Already present in CurrentUser\TrustedPublisher" -ForegroundColor Green
}

# 4. Install into CurrentUser\Root (Windows displays a one-time user confirmation prompt)
$inRoot = Get-ChildItem Cert:\CurrentUser\Root -ErrorAction SilentlyContinue |
    Where-Object { $_.Thumbprint -eq $cert.Thumbprint }
if (-not $inRoot) {
    Write-Host "Installing into CurrentUser\Root (confirm the Windows dialog once)..." -ForegroundColor Yellow
    Import-Certificate -FilePath $cerPath -CertStoreLocation Cert:\CurrentUser\Root | Out-Null
    Write-Host "Installed into CurrentUser\Root" -ForegroundColor Green
} else {
    Write-Host "Already present in CurrentUser\Root" -ForegroundColor Green
}

Write-Host "`nCertificate setup complete! Thumbprint: $($cert.Thumbprint)" -ForegroundColor Cyan
