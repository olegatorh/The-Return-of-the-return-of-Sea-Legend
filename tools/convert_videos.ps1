# Converts the game's .wmv films (RESOURCE\Videos) to Ogg Theora/Vorbis (.ogv) in port\videos, the only video format Godot plays.
# Needs ffmpeg with libtheora + libvorbis on PATH. The originals are never touched; existing outputs are skipped (-Force redoes them).
param([switch]$Force)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$src = Join-Path (Split-Path $root -Parent) 'RESOURCE\Videos'
$dst = Join-Path $root 'videos'
if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) { Write-Host 'ffmpeg not found on PATH' -ForegroundColor Red; exit 1 }
New-Item -ItemType Directory -Force $dst | Out-Null
foreach ($f in Get-ChildItem $src -Filter *.wmv) {
    $out = Join-Path $dst ($f.BaseName + '.ogv')
    if ((Test-Path $out) -and -not $Force) { Write-Host "skip $($f.Name)"; continue }
    Write-Host "convert $($f.Name)"
    & ffmpeg -v error -y -i $f.FullName -c:v libtheora -q:v 7 -c:a libvorbis -q:a 4 $out
    if ($LASTEXITCODE -ne 0) { Write-Host "failed: $($f.Name)" -ForegroundColor Red; Remove-Item $out -ErrorAction SilentlyContinue }
}
Write-Host 'done'
