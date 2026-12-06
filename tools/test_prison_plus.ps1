# Checks of the mod prison_plus (the extended jail), off-screen. Usage: powershell -ExecutionPolicy Bypass -File tools\test_prison_plus.ps1 [-Only 'regex']
# Every scenario arrests the hero through the head hunters (the q_hunters recipe) and drives the cell dialog; the result is read from the log.
param([string]$Only = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$tool = "$root\tools\godot_args.ps1"
$fail = 0

# the common start: quick load, hunters in the town of Redmond, "I will follow you", the cell dialog is open at frame ~5700
$arrest = '--ctl=Quick_Load@200;--set=Characters[0].enghunter=40@250;--call=DoReloadCharacterToLocation(QC_town,reload,reload1)@300;--call=CompleteQuestName(Land_HuntersBegin)@600;--answer=1@1400;--answer=3@1600;--answer=1@4300;--answer=1@4500'

function Run-Case([string]$name, [string]$args2, [string]$cfg, [string[]]$must, [string[]]$mustNot = @(), [string]$mods = 'prison_plus', [int]$timeout = 600) {
    if ($Only -and $name -notmatch $Only) { return 0 }
    Write-Host "== prison_plus: $name"
    if ($mods) { $env:SEADOGS_MODS = $mods } else { Remove-Item Env:SEADOGS_MODS -ErrorAction SilentlyContinue }
    if ($cfg) { $env:SEADOGS_MODCFG = $cfg } else { Remove-Item Env:SEADOGS_MODCFG -ErrorAction SilentlyContinue }
    $env:SEADOGS_SEED = '7'
    & powershell -ExecutionPolicy Bypass -File $tool -ArgText "$arrest;$args2" -Grep 'NOTHING' -Timeout $timeout -LogName "pp_$name" -ShotName "pp_$name.png" -Max 1 | Out-Null
    Remove-Item Env:SEADOGS_MODS, Env:SEADOGS_MODCFG, Env:SEADOGS_SEED -ErrorAction SilentlyContinue
    $logFile = "$root\game\pp_$name.log"
    if (-not (Test-Path $logFile)) { Write-Host "[$name] no log" -ForegroundColor Red; return 1 }
    $text = (Get-Content $logFile, "$logFile.err" -Encoding UTF8 -ErrorAction SilentlyContinue) -join "`n"
    if (-not (Test-Path "$root\game\pp_$name.png")) { Write-Host "[$name] the run did not reach the end (no screenshot)" -ForegroundColor Red; return 1 }
    $bad = $text -split "`n" | Where-Object { $_ -match '^\[errors\]|^\[unresolved\]|SCRIPT ERROR|Unhandled exception' }
    if ($bad) { Write-Host "[$name] problems:" -ForegroundColor Red; $bad | Select-Object -First 10 | ForEach-Object { Write-Host "  $_" }; return 1 }
    foreach ($m in $must) { if ($text -notmatch [regex]::Escape($m)) { Write-Host "[$name] expected in the log: $m" -ForegroundColor Red; return 1 } }
    foreach ($m in $mustNot) { if ($text -match [regex]::Escape($m)) { Write-Host "[$name] must NOT appear in the log: $m" -ForegroundColor Red; return 1 } }
    Write-Host "[$name] ok" -ForegroundColor Green
    return 0
}

# the cell: the hero keeps his money, the menu is the mod's (the first answer waits a night)
$fail += Run-Case 'cell' '--answer=1@5800;--dump=Characters[0].money@7300;--shot-frame=7400' '' @('[mod] arrest:', "node 'PP_Wait'", 'money = "100000"')
# the original jail without the mod: the money is taken, the old cell loop
$fail += Run-Case 'off' '--answer=1@5800;--dump=Characters[0].money@7300;--shot-frame=7400' '' @('money = "0"', "node 'GenPrison_Wait'") @('[mod] arrest:') ''
# the commandant steals the money
$fail += Run-Case 'theft' '--answer=1@5800;--dump=Characters[0].money@7300;--shot-frame=7400' 'prison_plus.TheftBase=100;prison_plus.TheftMax=100;prison_plus.TheftFromDay=1' @('[mod] theft on day 1', 'money = "0"')
# the court: the ransom is paid, the ship comes back
$fail += Run-Case 'court' '--set=Characters[0].PP.term=1@5700;--answer=1@5800;--answer=1@7400;--dump=Characters[0].ship.type@9500;--shot-frame=9600' '' @('[mod] court: moved to the fort yard', '[mod] release: ransom, ship lost 0', "node 'PP_CourtPay'") @('Type = "1000"')
# the letter to the crew: the cargo is sold, the money comes
$fail += Run-Case 'letter_sell' '--set=Characters[0].PP.morale0=90@5700;--set=Characters[0].PP.letter.kind=sell@5701;--set=Characters[0].PP.letter.due=1@5702;--answer=1@5800;--dump=Characters[0].money@7300;--shot-frame=7400' 'prison_plus.TheftBase=0;prison_plus.TheftStep=0' @('[mod] arrest:', 'letter reply: sell')
# the chaplain: the visit changes the term (or ends with the execution), no error
$fail += Run-Case 'chaplain' '--answer=3@5800;--answer=1@6000;--answer=2@8000;--answer=1@8300;--answer=1@8600;--dump=Characters[0].PP.term@10000;--shot-frame=10100' 'prison_plus.ChaplainChance=100' @("node 'Prison_Cell_death'")
# the escape with the crew waiting: bars, guards, the bay, the ship, the hunters of the navy at sea
$fail += Run-Case 'escape' '--set=Characters[0].PP.bars=2@5700;--set=Characters[0].PP.file=1@5701;--set=Characters[0].PP.bay=1@5702;--answer=2@5800;--answer=1@7400;--killgroup=PP_GUARD@7500;--call=DoReloadCharacterToLocation(Redmond_shore_02,reload,reload1)@8600;--goto=reload.boat@9500;--ctl=ChrAction@9550;--shot-frame=12500' '' @('[mod] escape: bay Redmond_shore_02', '[mod] bay: ship back', "group='PP_HUNT'") @() 'prison_plus' 700
# the escape without the crew: the ship is gone, the quest of revenge starts
$fail += Run-Case 'revenge' '--set=Characters[0].PP.bars=2@5700;--set=Characters[0].PP.file=1@5701;--answer=2@5800;--answer=1@7400;--killgroup=PP_GUARD@7500;--call=DoReloadCharacterToLocation(Redmond_shore_02,reload,reload1)@8600;--call=PP_RevengeDone()@9500;--shot-frame=9800' '' @('[mod] revenge: thief', '[mod] revenge done')
# the mutiny of the crew
$fail += Run-Case 'mutiny' '--call=PP_Mutiny()@5800;--dump=Characters[0].PP.shipLost@5900;--shot-frame=6000' '' @('[mod] mutiny: ship stolen', 'shipLost = "1"')
# the court in the yard: refusing the ransom = the original execution scene; a delay takes the hero back to the cell
$fail += Run-Case 'court_exec' '--set=Characters[0].PP.term=1@5700;--answer=1@5800;--answer=2@7400;--shot-frame=9000' '' @('[mod] court: moved to the fort yard', "node 'PP_Exec'")
$fail += Run-Case 'court_delay' '--set=Characters[0].PP.term=1@5700;--set=Characters[0].money=0@5701;--set=Characters[0].PP.morale0=90@5702;--answer=1@5800;--answer=1@7400;--dump=Characters[0].PP.term@9000;--shot-frame=9100' 'prison_plus.TheftBase=0;prison_plus.TheftStep=0' @('[mod] court: moved to the fort yard', "node 'PP_CourtDelay'")
# an officer leaves (the chance is forced): taken from the stored lists, remembered for the revenge quest
$fail += Run-Case 'officer' '--set=Characters[0].Fellows.Old.Officers.id1=5@5700;--answer=1@5800;--dump=Characters[0].Fellows.Old.Officers@7300;--shot-frame=7400' 'prison_plus.OfficerLeave=100;prison_plus.MutinyFromDay=1;prison_plus.TheftBase=0;prison_plus.TheftStep=0' @('[mod] officer left:')
# the wages screen: not shown in the cell; after the mutiny the arrears are cleared
$fail += Run-Case 'salary' '--set=Characters[0].CrewPayment=500@5700;--call=PP_Mutiny()@5800;--call=LaunchSalayScreen()@5900;--dump=Characters[0].CrewPayment@6000;--shot-frame=6100' '' @('[mod] salary screen skipped in jail') @('interfaces\salary.ini', 'CrewPayment = "500"')

if ($fail -eq 0) { Write-Host 'prison_plus: ALL OK' -ForegroundColor Green } else { Write-Host "prison_plus: FAILED ($fail)" -ForegroundColor Red }
exit $fail
