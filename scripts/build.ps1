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
$publishArgs = @(
    'publish', 'Husnexa.csproj', '-c', 'Release', '-r', 'win-x64',
    '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true'
)
if ($Version) { $publishArgs += "-p:Version=$Version" }

# The notices must name the exact FFmpeg that ships (the GPL ties the source offer to it),
# so that line is written from the program itself.
$first = (& 'Assets\ffmpeg\ffmpeg.exe' -version | Select-Object -First 1)
if ($first -notmatch 'version (\S*-g([0-9a-f]{7,40})\S*)') { throw "Cannot read the FFmpeg version from: $first" }
$ffVersion = $Matches[1]; $ffCommit = $Matches[2]
$utf8 = New-Object Text.UTF8Encoding $false
$notices = [IO.File]::ReadAllText((Join-Path $root 'THIRD-PARTY-NOTICES.md'), $utf8)
foreach ($mark in '{FFMPEG_VERSION}', '{FFMPEG_COMMIT}') {
    if (-not $notices.Contains($mark)) { throw "THIRD-PARTY-NOTICES.md has lost its $mark mark." }
}
$notices = $notices.Replace('{FFMPEG_VERSION}', $ffVersion).Replace('{FFMPEG_COMMIT}', $ffCommit)

Write-Host '[1/3] Publishing...'
& dotnet @publishArgs -o $out
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
[IO.File]::WriteAllText((Join-Path $out 'THIRD-PARTY-NOTICES.md'), $notices, $utf8)
Copy-Item 'LICENSE.GPLv3.txt' $out -Force

$built = Join-Path $out 'Husnexa.exe'
$named = Join-Path $out 'Husnexa - Media Compression Suite.exe'
Remove-Item (Join-Path $out '*.pdb') -ErrorAction SilentlyContinue

if ($Installer) {
    Write-Host '[2/3] Building installer...'
    # The installed app keeps its tools beside the exe instead of inside it
    & dotnet @publishArgs '-p:EmbedTools=false' -o (Join-Path $root 'publish\Installed')
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish (installer) failed.' }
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

Move-Item $built $named -Force
if ((Get-Item $named).Length -lt 100MB) { throw 'The single-file exe came out without its tools. Delete the obj folder and build again.' }

Write-Host "[3/3] Done: $named"
if ($Installer) { Get-ChildItem dist -Filter '*Setup*.exe' | ForEach-Object { Write-Host "      $($_.FullName)" } }
if ($Run) { Start-Process $named }
