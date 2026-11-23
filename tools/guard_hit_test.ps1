# Hero strikes a NEUTRAL town guard: the blow must land (Location_CharacterAttack), the script raises the group alarm (LAi_group_Attack) and the other soldiers of the town turn on the hero.
# usage: powershell -ExecutionPolicy Bypass -File tools\guard_hit_test.ps1 [-Location Oxbay_town] [-Soldier Eng_soldier_40]
param([string]$Location = 'Oxbay_town', [string]$Soldier = 'Eng_soldier_40', [string]$ShotName = 'guards.png')
$root = Split-Path $PSScriptRoot -Parent
$env:SEADOGS_MELEELOG = '1'
$env:SEADOGS_GRPLOG = '1'
$sw = (800..1300 | Where-Object { $_ % 15 -eq 0 } | ForEach-Object { "--swingany@$_" }) -join ';'
$args1 = "--ctl=Quick_Load@200;--call=DoReloadCharacterToLocation($Location,reload,reload1)@400;--key=E@700;--bring=${Soldier}:1.6@760;$sw;--shot-frame=1700"
& powershell -ExecutionPolicy Bypass -File "$root\tools\godot_args.ps1" -ArgText $args1 -ShotName $ShotName -LogName guards -Grep "$Soldier|alarm|\[fight\]|errors|unresolved|\[melee\]|\[grp\] Attack|\[chars\]" -Max 40 -Timeout 240
