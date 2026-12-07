# Runs the game with the given user args (after --) on a private desktop (invisible, silent; -Visible to watch) and waits; prints the log lines that match $Grep.
# usage: powershell -ExecutionPolicy Bypass -File tools\godot_args.ps1 -Grep 'dump|save' -ArgText "--ctl=Quick_Load@200;--dump=SHIP_BLACK_PEARL@400" ... (semicolon separated)
param([string]$ArgText, [string]$Grep = '.', [int]$Timeout = 300, [int]$Max = 60, [switch]$Visible, [string]$Resolution = '1280x720', [string]$ShotName = 'tool_run.png', [string]$LogName = 'tool_run', [string]$Engine = '')
$ArgList = $ArgText -split "\s*;\s*"      # semicolon separated, spaces around the semicolons ignored
$root = Split-Path $PSScriptRoot -Parent
if (-not $env:SEADOGS_OPTIONS_DIR) { $env:SEADOGS_OPTIONS_DIR = "$root\saves_test" }      # test runs keep their own options: they must not change the player's saves\options.txt
# the tests run the plain game: mods are off unless a scenario names them (SEADOGS_MODS=a,b); a mod changes the wind, the fog, the paint
if (-not $env:SEADOGS_MODS -and -not $env:SEADOGS_NOMODS -and -not $env:SEADOGS_MODS_USER) { $env:SEADOGS_NOMODS = '1' }      # SEADOGS_MODS_USER=1: the player's own switches (mods_state.ini) decide
$godot = "$root\godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe"
$log = "$root\game\$LogName.log"
Remove-Item $log, "$log.err" -ErrorAction SilentlyContinue
$pos = if ($Visible) { @('--position', '320,180') } else { @('--audio-driver', 'Dummy') }      # hidden runs (a private Windows desktop) are also silent
$gargs = @('--path', "`"$root\game`"") + $pos + @('--resolution', $Resolution) + @($Engine -split ' ' | Where-Object { $_ }) + @('--') + $ArgList + @($(if ($ShotName -match ' ') { "`"--shot=$ShotName`"" } else { "--shot=$ShotName" }))
. "$PSScriptRoot\HiddenDesktop.ps1"
$p = if ($Visible) { Start-Process $godot -ArgumentList $gargs -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru -NoNewWindow } else { Start-Hidden $godot $gargs $log "$log.err" }
if (-not $p.WaitForExit($Timeout * 1000)) { $p.Kill(); Write-Host 'TIMEOUT' }
Get-Content $log, "$log.err" -Encoding UTF8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $Grep } | Select-Object -First $Max
