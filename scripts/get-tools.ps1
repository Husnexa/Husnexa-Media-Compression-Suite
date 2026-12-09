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

$sources = @{
    FFmpeg    = 'https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip'
    MediaInfo = 'https://mediaarea.net/download/binary/mediainfo/24.11/MediaInfo_CLI_24.11_Windows_x64.zip'
}

function Get-Tool {
    param([string]$Label, [string]$Url, [string]$DestDir, [string[]]$Files)

    $missing = $Files | Where-Object { -not (Test-Path (Join-Path $DestDir $_)) }
    if (-not $Force -and -not $missing) { Write-Host "[ok] $Label already in $DestDir"; return }

    Write-Host "[..] Downloading $Label"
    $zip = Join-Path $work "$Label.zip"
    $out = Join-Path $work $Label
    Invoke-WebRequest -Uri $Url -OutFile $zip
    Expand-Archive -Path $zip -DestinationPath $out -Force

    New-Item -ItemType Directory -Force $DestDir | Out-Null
    foreach ($f in $Files) {
        $hit = Get-ChildItem $out -Recurse -Filter $f | Select-Object -First 1
        if (-not $hit) { throw "$f was not found inside the $Label download." }
        Copy-Item $hit.FullName (Join-Path $DestDir $f) -Force
        Write-Host "     $f"
    }
}

New-Item -ItemType Directory -Force $work | Out-Null
try {
    Get-Tool 'FFmpeg'    $sources.FFmpeg    (Join-Path $root 'Assets\ffmpeg')    @('ffmpeg.exe', 'ffprobe.exe')
    Get-Tool 'MediaInfo' $sources.MediaInfo (Join-Path $root 'Assets\mediainfo') @('MediaInfo.exe')
    Write-Host "`nDone. Next: .\scripts\build.ps1"
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
