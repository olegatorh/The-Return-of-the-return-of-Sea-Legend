# Makes the port independent of the original game folder: copies the game data (RESOURCE) into port\gamedata\RESOURCE.
# Afterwards the port reads everything it needs from its own folder (the Godot runtime in port\godot, the scripts in port\addon\merged\PROGRAM, the data in port\gamedata).
# The original game folder is only READ (nothing in it is changed or moved). Run it once; run it again after an update to refresh changed files.
# usage: powershell -ExecutionPolicy Bypass -File tools\make_standalone.ps1 [-Source <original game folder>]
param([string]$Source = '')
$port = Split-Path $PSScriptRoot -Parent
if (-not $Source) { $Source = Split-Path $port -Parent }
$src = Join-Path $Source 'RESOURCE'
$dst = Join-Path $port 'gamedata\RESOURCE'
if (-not (Test-Path $src)) { Write-Host "No RESOURCE folder in '$Source' - pass the original game folder with -Source." -ForegroundColor Red; exit 1 }
New-Item -ItemType Directory -Force $dst | Out-Null
Write-Host "Copying $src -> $dst (about 3.3 GB, a few minutes) ..."
# /E all sub folders, /XO skip files that are already up to date, /COPY:DT keep data and times; quiet listing
robocopy $src $dst /E /XO /COPY:DT /R:2 /W:2 /NFL /NDL /NJH /NP | Select-Object -Last 14
if ($LASTEXITCODE -ge 8) { Write-Host "robocopy failed (exit $LASTEXITCODE)" -ForegroundColor Red; exit 1 }
$n1 = (Get-ChildItem $src -Recurse -File).Count; $n2 = (Get-ChildItem $dst -Recurse -File).Count
Write-Host "files: source $n1, copy $n2"
if ($n1 -ne $n2) { Write-Host 'The counts differ: run the script again.' -ForegroundColor Yellow; exit 2 }
Write-Host 'Done: the port now runs from its own folder (the original game folder is no longer read).' -ForegroundColor Green
