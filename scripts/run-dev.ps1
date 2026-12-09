# Runs the app straight from source (Debug). Needs the tools from .\scripts\get-tools.ps1.
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)
if (-not (Test-Path 'Assets\ffmpeg\ffmpeg.exe')) { throw 'Run .\scripts\get-tools.ps1 first.' }
dotnet run --project Husnexa.csproj -c Debug
