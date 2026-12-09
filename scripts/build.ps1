<#
.SYNOPSIS
  Builds Husnexa into one self-contained exe, and optionally the Inno Setup installer.

.EXAMPLE
  .\scripts\build.ps1                 # publish\Husnexa\Husnexa - Media Compression Suite.exe
  .\scripts\build.ps1 -Installer      # also dist\...Setup x.y.z.exe
  .\scripts\build.ps1 -Run            # start it afterwards
#>
[CmdletBinding()]
param(
    [switch]$Installer,
    [switch]$Run,
    [string]$Version
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '.NET 8 SDK not found. Install it from https://dotnet.microsoft.com/download'
}
foreach ($f in 'Assets\ffmpeg\ffmpeg.exe', 'Assets\ffmpeg\ffprobe.exe', 'Assets\mediainfo\MediaInfo.exe') {
    if (-not (Test-Path $f)) { throw "$f is missing. Run .\scripts\get-tools.ps1 first." }
}

$out = Join-Path $root 'publish\Husnexa'
$args = @(
    'publish', 'Husnexa.csproj', '-c', 'Release', '-r', 'win-x64',
    '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true',
    '-o', $out
)
if ($Version) { $args += "-p:Version=$Version" }

Write-Host '[1/3] Publishing...'
& dotnet @args
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

$built = Join-Path $out 'Husnexa.exe'
$named = Join-Path $out 'Husnexa - Media Compression Suite.exe'
Remove-Item (Join-Path $out '*.pdb') -ErrorAction SilentlyContinue

if ($Installer) {
    Write-Host '[2/3] Building installer...'
    $iscc = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { throw 'Inno Setup 6 not found. Get it from https://jrsoftware.org/isdl.php' }

    New-Item -ItemType Directory -Force dist | Out-Null
    $isccArgs = @('installer\Husnexa.iss')
    if ($Version) { $isccArgs = @("/DAppVersion=$Version") + $isccArgs }
    & $iscc @isccArgs
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed.' }
}

# Renamed only after the installer has read the original name
Move-Item $built $named -Force

Write-Host "[3/3] Done: $named"
if ($Installer) { Get-ChildItem dist -Filter '*Setup*.exe' | ForEach-Object { Write-Host "      $($_.FullName)" } }
if ($Run) { Start-Process $named }
