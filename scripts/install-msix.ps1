# Signs the unsigned MSIX from scripts\build-msix.ps1 with a local self-signed
# certificate and installs it for the current user.
#
#   powershell -ExecutionPolicy Bypass -File scripts\install-msix.ps1
#   powershell -ExecutionPolicy Bypass -File scripts\install-msix.ps1 -Uninstall
#
# Needs an elevated PowerShell: the certificate has to be trusted in
# Cert:\LocalMachine\TrustedPeople (CurrentUser\TrustedPeople yields
# 0x800B0109). `Add-AppxPackage` always requires a signed package, so Developer
# Mode alone is NOT enough for the .msix produced by build-msix.ps1.

[CmdletBinding()]
param(
    [string]$Package,
    [string]$Publisher = 'CN=AriaDownloader',
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'

function Assert-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run this script from an elevated PowerShell (the certificate must be trusted machine-wide).'
    }
}

function Get-SignTool {
    $candidates = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } |
        Sort-Object FullName -Descending
    if (-not $candidates) {
        throw 'signtool.exe not found. Install the Windows SDK (Windows App SDK prerequisites).'
    }

    return $candidates[0].FullName
}

if ($Uninstall) {
    Get-AppxPackage -Name AriaDownloader -ErrorAction SilentlyContinue |
        ForEach-Object { Remove-AppxPackage -Package $_.PackageFullName }
    Write-Host 'AriaDownloader removed. %LOCALAPPDATA%\AriaDownloader is kept.'
    return
}

Assert-Administrator

$root = Split-Path -Parent $PSScriptRoot

if (-not $Package) {
    $Package = Get-ChildItem (Join-Path $root 'dist\msix') -Filter '*_x64_unsigned.msix' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1 -ExpandProperty FullName
    if (-not $Package) {
        throw 'No unsigned package found. Run scripts\build-msix.ps1 first.'
    }
}

if (-not (Test-Path -LiteralPath $Package)) {
    throw "Package not found: $Package"
}

$signtool = Get-SignTool

$cert = Get-ChildItem Cert:\CurrentUser\My |
    Where-Object { $_.Subject -eq $Publisher -and $_.NotAfter -gt (Get-Date) } |
    Sort-Object NotAfter -Descending |
    Select-Object -First 1

if (-not $cert) {
    Write-Host "Creating a self-signed certificate for $Publisher..."
    $cert = New-SelfSignedCertificate -Type Custom -Subject $Publisher `
        -KeyUsage DigitalSignature -KeySpec Signature `
        -CertStoreLocation 'Cert:\CurrentUser\My' `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}') `
        -NotAfter (Get-Date).AddYears(5) `
        -FriendlyName 'AriaDownloader Self-Signed'
}

$trustedPath = "Cert:\LocalMachine\TrustedPeople\$($cert.Thumbprint)"
if (-not (Test-Path $trustedPath)) {
    Write-Host 'Trusting the certificate in LocalMachine\TrustedPeople...'
    $cer = Join-Path $env:TEMP 'AriaDownloader.cer'
    Export-Certificate -Cert $cert -FilePath $cer | Out-Null
    Import-Certificate -FilePath $cer -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null
    Remove-Item $cer -Force
}

# A running instance keeps files under WindowsApps open.
Get-Process AriaDownloader -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 2

$signed = Join-Path $env:TEMP 'AriaDownloader_signed.msix'
Copy-Item -LiteralPath $Package -Destination $signed -Force
& $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $signed | Out-Null
if ((Get-AuthenticodeSignature $signed).Status -ne 'Valid') {
    throw 'Signing failed; the package signature is not valid.'
}

# Same Identity + version cannot be installed twice.
Get-AppxPackage -Name AriaDownloader -ErrorAction SilentlyContinue |
    ForEach-Object { Remove-AppxPackage -Package $_.PackageFullName }

Add-AppxPackage -Path $signed
Remove-Item $signed -Force

Get-AppxPackage -Name AriaDownloader |
    Select-Object Name, Version, Status, InstallLocation | Format-List
