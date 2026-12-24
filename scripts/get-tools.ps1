<#
.SYNOPSIS
  Downloads the FFmpeg, FFprobe and MediaInfo command-line tools that Husnexa embeds in its exe.

.DESCRIPTION
  Run once before the first build. Files land in Assets\ffmpeg and Assets\mediainfo
  (both are git-ignored). Existing files are kept unless -Force is given.
#>
[CmdletBinding()]
param([switch]$Force)

$ErrorActionPreference = 'Stop'
$ProgressPreference    = 'SilentlyContinue'

$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) ("husnexa-tools-" + [guid]::NewGuid().ToString('N'))

# Fixed versions with checksums, so every build contains exactly the same tools. To move to a newer
# FFmpeg, take a month-end "autobuild" (BtbN keeps those) and copy its SHA-256 from the release page.
$ffmpeg = @{
    Url    = 'https://github.com/BtbN/FFmpeg-Builds/releases/download/autobuild-2026-11-30-12-45/ffmpeg-N-129410-g7deb6639f9-win64-gpl.zip'
    ZipSha = '18fbb8bf7aea6afd9defd850778e71f5944131b7cab49f5e32931fe8826a3822'
}
$mediaInfo = @{
    Url    = 'https://mediaarea.net/download/binary/mediainfo/24.11/MediaInfo_CLI_24.11_Windows_x64.zip'
    ExeSha = '5c2b42268c937dd369a62d5f6d5fbfc1115ff0713a299830da994f71a547c2f3'
}

function Assert-Sha {
    param([string]$Path, [string]$Expected)
    $actual = (Get-FileHash $Path -Algorithm SHA256).Hash
    if ($actual -ne $Expected) { throw "$(Split-Path -Leaf $Path) is not the expected file (SHA-256 $actual)." }
}

function Get-Tool {
    param([string]$Label, [hashtable]$Source, [string]$DestDir, [string[]]$Files)

    $missing = $Files | Where-Object { -not (Test-Path (Join-Path $DestDir $_)) }
    if (-not $Force -and -not $missing) { Write-Host "[ok] $Label already in $DestDir"; return }

    Write-Host "[..] Downloading $Label"
    $zip = Join-Path $work "$Label.zip"
    $out = Join-Path $work $Label
    Invoke-WebRequest -Uri $Source.Url -OutFile $zip
    if ($Source.ZipSha) { Assert-Sha $zip $Source.ZipSha }
    Expand-Archive -Path $zip -DestinationPath $out -Force

    New-Item -ItemType Directory -Force $DestDir | Out-Null
    foreach ($f in $Files) {
        $hit = Get-ChildItem $out -Recurse -Filter $f | Select-Object -First 1
        if (-not $hit) { throw "$f was not found inside the $Label download." }
        if ($Source.ExeSha) { Assert-Sha $hit.FullName $Source.ExeSha }
        Copy-Item $hit.FullName (Join-Path $DestDir $f) -Force
        Write-Host "     $f"
    }
}

New-Item -ItemType Directory -Force $work | Out-Null
try {
    Get-Tool 'FFmpeg'    $ffmpeg    (Join-Path $root 'Assets\ffmpeg')    @('ffmpeg.exe', 'ffprobe.exe')
    Get-Tool 'MediaInfo' $mediaInfo (Join-Path $root 'Assets\mediainfo') @('MediaInfo.exe')
    Write-Host "`nDone. Next: .\scripts\build.ps1"
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
