# Builds the self-contained Release app and packages it as an unsigned MSIX.
#
#   powershell -ExecutionPolicy Bypass -File scripts\build-msix.ps1
#
# The app keeps WindowsPackageType=None for normal (unpackaged) development builds;
# this script switches the same project to the MSIX packaging targets for the
# duration of the build, so both flavours come from one source tree.
#
# The resulting package is NOT signed. Windows only installs it with Developer
# Mode enabled, or after signing it with a certificate that is trusted on the
# target machine. See docs/BUILD.md.

[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\AriaDownloader.App\AriaDownloader.App.csproj'
$manifestPath = Join-Path $root 'src\AriaDownloader.App\Package.appxmanifest'

if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $root 'dist\msix'
}

if (-not (Test-Path $project)) { throw "Project not found: $project" }
if (-not (Test-Path $manifestPath)) { throw "Manifest not found: $manifestPath" }

$manifestText = Get-Content -LiteralPath $manifestPath -Raw
if ($manifestText -notmatch 'Identity[^>]*Version="(?<v>[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+)"') {
    throw "Cannot read Identity Version from $manifestPath"
}
$version = $Matches['v']
$optimize = if ($Configuration -eq 'Release') { 'true' } else { 'false' }

$work = Join-Path $OutputDirectory 'packaging'
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $work -Force | Out-Null

Write-Host "Building $Configuration MSIX (x64, self-contained, unsigned)..."
dotnet publish $project `
    -c $Configuration `
    -r win-x64 `
    --self-contained true `
    -p:Optimize=$optimize `
    -p:WindowsPackageType=MSIX `
    -p:EnableMsixTooling=true `
    -p:GenerateAppxPackageOnBuild=true `
    -p:AppxPackageSigningEnabled=false `
    -p:AppxBundle=Never `
    "-p:AppxPackageDir=$work\"

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$package = Get-ChildItem $work -Recurse -Filter *.msix |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1
if (-not $package) {
    throw "No .msix was produced under $work"
}

$target = Join-Path $OutputDirectory ("AriaDownloader_{0}_x64_unsigned.msix" -f $version)
Copy-Item $package.FullName $target -Force
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue

$signature = (Get-AuthenticodeSignature $target).Status
$sizeMb = [math]::Round((Get-Item $target).Length / 1MB, 1)

Write-Host ""
Write-Host "Package : $target"
Write-Host "Version : $version"
Write-Host "Size    : $sizeMb MB"
Write-Host "Signed  : $signature"
