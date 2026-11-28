# Fetches the aria2-next engine into .\engine.
#
#   .\scripts\fetch-engine.ps1                 # download 3.1.2 for win-x64
#   .\scripts\fetch-engine.ps1 -Force          # replace an existing copy
#   .\scripts\fetch-engine.ps1 -FromPath C:\path\aria2-next.exe   # offline copy
#
# The engine is GPLv2 software and is kept as a separate executable; it is
# never linked into AriaDownloader.dll/exe.

[CmdletBinding()]
param(
    [string]$Version = '3.1.2',
    [string]$Destination,
    [string]$FromPath,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$root = if ($PSScriptRoot) { Split-Path -Parent $PSScriptRoot } else { (Get-Location).Path }
if (-not $Destination) {
    $Destination = Join-Path $root 'engine'
}

$assetName = "aria2-next-$Version-windows-x86_64.exe"
$releaseBase = "https://github.com/AnInsomniacy/aria2-next/releases/download/v$Version"
$repoBase = "https://raw.githubusercontent.com/AnInsomniacy/aria2-next/v$Version"
$target = Join-Path $Destination 'aria2-next.exe'

New-Item -ItemType Directory -Path $Destination -Force | Out-Null

if ((Test-Path $target) -and -not $Force) {
    Write-Host "engine already present: $target (use -Force to replace it)"
    exit 0
}

if ($FromPath) {
    if (-not (Test-Path $FromPath)) {
        throw "no such file: $FromPath"
    }

    Copy-Item $FromPath $target -Force
    Write-Host "copied $FromPath -> $target"
}
else {
    $temp = Join-Path ([IO.Path]::GetTempPath()) $assetName
    try {
        Write-Host "downloading $assetName ..."
        Invoke-WebRequest -Uri "$releaseBase/$assetName" -OutFile $temp -UseBasicParsing

        Write-Host 'verifying SHA-256 against the published checksums ...'
        $response = Invoke-WebRequest -Uri "$releaseBase/aria2-next-$Version-checksums.sha256" -UseBasicParsing
        # Windows PowerShell 5.1 hands back a string, PowerShell 7 a byte[].
        $text = if ($response.Content -is [byte[]]) {
            [Text.Encoding]::UTF8.GetString($response.Content)
        }
        else {
            [string]$response.Content
        }

        $expected = $null
        foreach ($line in ($text -split "\r?\n")) {
            $parts = $line.Trim() -split '\s+'
            if ($parts.Count -ge 2 -and $parts[1] -eq $assetName) {
                $expected = $parts[0]
                break
            }
        }

        if (-not $expected) {
            throw "checksum for $assetName was not published"
        }

        $actual = (Get-FileHash $temp -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actual -ne $expected.ToLowerInvariant()) {
            throw "checksum mismatch: expected $expected, got $actual"
        }

        Move-Item $temp $target -Force
        Write-Host "downloaded $target ($actual)"
    }
    finally {
        if (Test-Path $temp) {
            Remove-Item $temp -Force -ErrorAction SilentlyContinue
        }
    }
}

# Keep the licence and the upstream notice next to the binary.
foreach ($file in 'COPYING', 'README.md') {
    $out = Join-Path $Destination ($(if ($file -eq 'README.md') { 'README-aria2-next.md' } else { $file }))
    if ((Test-Path $out) -and -not $Force) {
        continue
    }

    try {
        Invoke-WebRequest -Uri "$repoBase/$file" -OutFile $out -UseBasicParsing
        Write-Host "fetched $out"
    }
    catch {
        Write-Warning "could not fetch $file : $($_.Exception.Message)"
    }
}

Write-Host 'engine ready.'
