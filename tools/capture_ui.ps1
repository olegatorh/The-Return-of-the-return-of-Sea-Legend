# Screenshots of every UI view of the game (interface screens, HUDs, dialog, world map) for the UI review (docs/UI_VIEWS.md).
# Each view is one Godot run: load saves\quicksave.sdsave, open the view through its script launcher or a test hook, take a screenshot.
# usage: powershell -ExecutionPolicy Bypass -File tools\capture_ui.ps1 [-Only <regex of view names>] [-Out <folder>] [-Show] [-Resolution 1280x720]
# The runs are invisible (a private Windows desktop, tools\HiddenDesktop.ps1) and silent (dummy audio driver); -Show puts the window on screen with sound.
# Output: <Out>\<view>.png, <Out>\logs\<view>.log, <Out>\index.tsv (view, ok, interface ini files opened, problems).
param([string]$Only = '', [string]$Out = '', [switch]$Show, [switch]$Hidden, [switch]$SheetOnly, [string]$Resolution = '1280x720')   # -SheetOnly: only rebuild contact_sheet.png / index.html from the existing shots
$root = Split-Path $PSScriptRoot -Parent
. "$PSScriptRoot\HiddenDesktop.ps1"      # Start-Hidden: runs on a private desktop, nothing on the user's screen
if (-not $Out) { $Out = Join-Path $root 'ui_shots' }
New-Item -ItemType Directory -Force $Out, (Join-Path $Out 'logs') | Out-Null
$godot = "$root\godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe"
if (-not (Test-Path "$root\saves\quicksave.sdsave")) { Write-Host 'no saves\quicksave.sdsave: play to the first location and press F4 (or run the intro with --ctl=Quick_Save)' -ForegroundColor Red; exit 1 }
$env:SEADOGS_OPTIONS_DIR = "$root\saves_test"      # the tests' own options, not the player's
$env:SEADOGS_NOMODS = '1'                          # the plain game: mods change some screens

$Q = @('--ctl=Quick_Load@200', '--call=initTutMainCharacterShip()@300')                          # every view starts in the quicksave with a ship
$S = $Q + @('--call=SetPlayerShipLocation(184)@320', '--goto=reload.reload1@400', '--ctl=ChrAction@450', '--sail=+1@700')   # leave the town port: at sea
$M = $S + @('--seapos=-600,-101,4.71@720', '--ctl=BI_MapEnter@1000', '--ctl=BI_MapEnter@1100')                             # sea -> world map
# the quicksave hero has the sword out (first-quest mutiny) and no dialog partner nearby: talk to the Antigua tavern keeper, as the quest tests do
$T = @('--ctl=Quick_Load@200', '--set=Characters[0].location.from_sea=Antigua_port@256', '--call=DoReloadCharacterToLocation(Antigua_Tavern,reload,reload1)@300',
       '--call=LAi_SetFightMode(#Blaze,0)@560', '--dialog=Ronald_Shorter@600')
$E = '#Cayman+Commander'                                                                        # an enemy captain / commandant for the capture screens
function Call([string]$fn, [int]$shot = 520) { return , ($Q + @("--call=$fn@400", "--shot-frame=$shot")) }

# name, group, user args, timeout (s), extra env (name=value;...)
$views = @(
    # --- main menu and game setup ---
    @('mainmenu',       'menu',      @('--shot-frame=300'), 120, ''),
    @('mods',           'menu',      @('--click=B_MODS@300', '--shot-frame=420'), 120, ''),
    @('newgame',        'menu',      @('--click=B_NEWGAME@200', '--shot-frame=380'), 120, ''),
    @('escmenu',        'menu',      ($Q + @('--ctl=MainMenuDouble@400', '--shot-frame=520')), 150, ''),
    @('options',        'menu',      (Call 'LaunchOptionScreen()'), 150, ''),
    @('save',           'menu',      (Call 'LaunchSaveGame()'), 150, ''),
    @('load',           'menu',      (Call 'LaunchLoadGame()'), 150, ''),
    @('help',           'menu',      (Call 'LaunchHelpScreen()'), 150, ''),
    # --- the captain's book (F2 screens) ---
    @('character',      'book',      (Call 'LaunchCharacter(#Blaze)'), 150, ''),
    @('perks_self',     'book',      (Call 'LaunchPerksScreen(#Blaze,self)'), 150, ''),
    @('perks_ship',     'book',      (Call 'LaunchPerksScreen(#Blaze,ship)'), 150, ''),
    @('items',          'book',      (Call 'LaunchItems()'), 150, ''),
    @('shipstate',      'book',      (Call 'LaunchShipState()'), 150, ''),
    @('shiphold',       'book',      (Call 'LaunchShipHold()'), 150, ''),
    @('passengers',     'book',      (Call 'LaunchPassengers(#Blaze)'), 150, ''),
    @('questbook',      'book',      (Call 'LaunchBOALQuestBook()'), 150, ''),
    @('tradebook',      'book',      (Call 'LaunchTradeBook()'), 150, ''),
    @('nations',        'book',      (Call 'LaunchNationRelation()'), 150, ''),
    @('statistic',      'book',      (Call 'LaunchBoalStatisticScreen(#Blaze)'), 150, ''),
    @('pricelist',      'book',      (Call 'LaunchPriceList()'), 150, ''),
    @('boalmap',        'book',      (Call 'LaunchBoalMapScreen()'), 150, ''),
    @('mapcabin',       'book',      (Call 'LaunchMapGood_cabin()'), 150, ''),
    # --- trade and town services ---
    @('store',          'town',      (Call 'LaunchStore(0)'), 150, ''),
    @('itemstrade',     'town',      (Call 'LaunchItemsTrade(#William+Blaker)'), 150, ''),
    @('officeritems',   'town',      (Call 'LaunchCharacterItemChange(#William+Blaker)'), 150, ''),
    @('shipyard',       'town',      (Call 'LaunchShipyard(#Esteban+Castillo)'), 150, ''),
    @('cannons',        'town',      (Call 'LaunchCannons()'), 150, ''),
    @('hirecrew',       'town',      (Call 'LaunchHireCrew()'), 150, ''),
    @('freehero',       'town',      (Call 'LaunchFreeHeroList()'), 150, ''),
    @('frameform',      'town',      (Call 'LaunchFrameForm()'), 150, ''),
    @('materials',      'town',      (Call "LaunchMaterialsBuild($E)"), 150, ''),
    @('repayment',      'town',      (Call 'LaunchRepaymentColony()'), 150, ''),
    @('salary',         'town',      (Call 'LaunchSalayScreen()'), 150, ''),
    @('nationlegend',   'town',      (Call 'LaunchNationLegend()'), 150, ''),
    @('cards',          'town',      (Call 'LaunchCardsGame()'), 150, ''),
    @('dice',           'town',      (Call 'LaunchDiceGame()'), 150, ''),
    # --- boarding, transfer, capture ---
    @('transfermain',   'capture',   (Call "LaunchTransferMain(#Blaze,$E)"), 150, ''),
    @('transfergoods',  'capture',   (Call "LaunchTransferGoods(#Blaze,$E)"), 150, ''),
    @('transfercrew',   'capture',   (Call "LaunchTransferCrew(#Blaze,$E)"), 150, ''),
    @('transferchars',  'capture',   (Call "LaunchTransferCharacter(#Blaze,$E)"), 150, ''),
    @('ransackmain',    'capture',   (Call "LaunchRansackMain(#Blaze,$E)"), 150, ''),
    @('ransackcrew',    'capture',   (Call "LaunchRansackCrew(#Blaze,$E)"), 150, ''),
    @('ransackcaptain', 'capture',   (Call "LaunchRansackCaptain(#Blaze,$E)"), 150, ''),
    @('ransackjoin',    'capture',   (Call "LaunchRansackJoin(#Blaze,$E)"), 150, ''),
    @('fortcapture',    'capture',   (Call "LaunchFortCapture(#Blaze,$E)"), 150, ''),
    @('citycapture',    'capture',   (Call "LaunchCityCapture($E)"), 150, ''),
    @('munitycapture',  'capture',   (Call "LaunchMunityCapture($E)"), 150, ''),
    @('colonycapture',  'capture',   (Call "LaunchColonyCapture($E)"), 150, ''),
    @('colonymunity',   'capture',   (Call "LaunchColonyMunity($E)"), 150, ''),
    @('colonysiege',    'capture',   (Call "LaunchColonySiege($E)"), 150, ''),
    @('fortsescadr',    'capture',   (Call 'LaunchFortsEscadr()'), 150, ''),
    @('fortsendsiege',  'capture',   (Call 'LaunchFortsEndSiege()'), 150, ''),
    # --- cheat / debug / addon screens (F-keys in seadogs.c) ---
    @('addonteam',      'debug',     (Call 'LaunchAddonTeamScreen()'), 150, ''),
    @('setup',          'debug',     (Call 'LaunchBoalSetupScreen()'), 150, ''),
    @('beta',           'debug',     (Call 'LaunchBoalBetaScreen()'), 150, ''),
    @('debug1',         'debug',     (Call 'LaunchBoalDebugScreen()'), 150, ''),
    @('debug2',         'debug',     (Call 'LaunchBoalDebugScreenSecond()'), 150, ''),
    # --- HUDs and windows drawn by the engine (not xinterface) ---
    @('land_hud',       'hud',       ($Q + @('--shot-frame=420')), 150, ''),
    @('land_commands',  'hud',       ($Q + @('--key=Enter@400', '--shot-frame=470')), 150, ''),
    # the dialog window (after one answer)
    @('dialog',         'hud',       ($T + @('--answer=1@760', '--shot-frame=900')), 150, ''),
    @('sea_hud',        'hud',       ($S + @('--shot-frame=950')), 240, ''),
    # the telescope shows ship information only with a ship in view: meet a world map encounter, park its ship abeam (as the boarding tests do)
    @('sea_telescope',  'hud',       ($M + @('--mappos=-193,768,0@1200', '--act@1250', '--seapos=-110,100,0@2400', '--duel@2450', '--shot-frame=2700')), 300, 'SEADOGS_SCOPE=2500;SEADOGS_DUELDIST=120'),
    @('sea_commands',   'hud',       ($S + @('--key=Enter@900', '--shot-frame=960')), 240, ''),
    @('worldmap',       'hud',       ($M + @('--shot-frame=1400')), 240, ''),
    @('worldmap_event', 'hud',       ($M + @('--mappos=-193,768,0@1200', '--mapmeet@1250', '--shot-frame=1290')), 240, '')
)

$rows = @("view`tgroup`tok`tini`tproblems")
foreach ($v in $views) {
    $name, $group, $uargs, $timeout, $envs = $v
    if ($SheetOnly -or ($Only -and $name -notmatch $Only)) { continue }
    $shot = Join-Path $Out "$name.png"; $log = Join-Path $Out "logs\$name.log"
    Remove-Item $shot, $log, "$log.err" -ErrorAction SilentlyContinue
    $set = @(); foreach ($kv in ($envs -split ';' | Where-Object { $_ })) { $k, $val = $kv -split '=', 2; Set-Item "Env:$k" $val; $set += $k }
    $win = if ($Show) { @('--position', '320,180') } else { @('--audio-driver', 'Dummy') }      # on a private desktop and silent unless -Show
    Write-Host "== $name" -NoNewline
    $gargs = @('--path', "`"$root\game`"") + $win + @('--resolution', $Resolution, '--') + $uargs + @("--shot=$shot")
    $p = if ($Show) { Start-Process $godot -ArgumentList $gargs -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru -NoNewWindow } else { Start-Hidden $godot $gargs $log "$log.err" }
    if (-not $p.WaitForExit($timeout * 1000)) { $p.Kill() }
    foreach ($k in $set) { Remove-Item "Env:$k" }
    $text = (Get-Content $log, "$log.err" -Encoding UTF8 -ErrorAction SilentlyContinue) -join "`n"
    $inis = @([regex]::Matches($text, '(?i)[\w]+\.ini') | ForEach-Object { $_.Value } | Where-Object { $_ -notmatch '^(?i)(options|settings|mod|mods_state|engine|interfaces|defaultnode|pictures|sound_scheme|controls)\.ini$' } | Select-Object -Unique)
    $bad = @($text -split "`n" | Where-Object { $_ -match '^\[errors\]|^\[unresolved\]|SCRIPT ERROR|^ERROR: System\.|Unhandled exception' })
    $ok = (Test-Path $shot) -and $bad.Count -eq 0
    Write-Host $(if ($ok) { '  ok' } elseif (Test-Path $shot) { "  shot, $($bad.Count) problem line(s)" } else { '  NO SCREENSHOT' }) -ForegroundColor $(if ($ok) { 'Green' } else { 'Yellow' })
    $rows += "$name`t$group`t$(if ($ok) { 'ok' } elseif (Test-Path $shot) { 'problems' } else { 'no-shot' })`t$($inis -join ',')`t$((($bad | Select-Object -First 3) -join ' | ') -replace "`t", ' ')"
}
if (-not $SheetOnly) {
    # a partial run (-Only) updates its rows and keeps the others; rows follow the order of $views
    $idx = Join-Path $Out 'index.tsv'; $byName = @{}
    if (Test-Path $idx) { Get-Content $idx -Encoding UTF8 | Select-Object -Skip 1 | ForEach-Object { $byName[($_ -split "`t")[0]] = $_ } }
    $rows | Select-Object -Skip 1 | ForEach-Object { $byName[($_ -split "`t")[0]] = $_ }
    $rows = @($rows[0]) + @($views | ForEach-Object { $byName[$_[0]] } | Where-Object { $_ })
    $rows | Set-Content $idx -Encoding UTF8
    Write-Host "index: $(Join-Path $Out 'index.tsv')"
}

# contact sheet (all views on one picture, 6 per row, labelled) and a gallery page for the review
Add-Type -AssemblyName System.Drawing
$list = @(Import-Csv (Join-Path $Out 'index.tsv') -Delimiter "`t" | Where-Object { Test-Path (Join-Path $Out "$($_.view).png") })
$tw = 320; $th = 180; $lab = 18; $cols = 6; $rowsN = [math]::Ceiling($list.Count / $cols)
$sheet = New-Object System.Drawing.Bitmap ($tw * $cols), (($th + $lab) * $rowsN)
$gfx = [System.Drawing.Graphics]::FromImage($sheet); $gfx.Clear([System.Drawing.Color]::Black)
$gfx.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$font = New-Object System.Drawing.Font 'Segoe UI', 10
for ($i = 0; $i -lt $list.Count; $i++) {
    $x = ($i % $cols) * $tw; $y = [math]::Floor($i / $cols) * ($th + $lab)
    $img = [System.Drawing.Image]::FromFile((Join-Path $Out "$($list[$i].view).png"))
    $gfx.DrawImage($img, $x, $y + $lab, $tw, $th); $img.Dispose()
    $brush = if ($list[$i].ok -eq 'ok') { [System.Drawing.Brushes]::White } else { [System.Drawing.Brushes]::Orange }
    $gfx.DrawString("$($i + 1). $($list[$i].view)", $font, $brush, $x + 2, $y)
}
$sheet.Save((Join-Path $Out 'contact_sheet.png'), [System.Drawing.Imaging.ImageFormat]::Png); $gfx.Dispose(); $sheet.Dispose()
$html = @('<!DOCTYPE html><html><head><meta charset="utf-8"><title>UI views</title><style>body{background:#111;color:#ddd;font:14px Segoe UI,sans-serif;margin:16px}',
    '.g{display:grid;grid-template-columns:repeat(auto-fill,minmax(420px,1fr));gap:14px}figure{margin:0}img{width:100%;border:1px solid #333}figcaption{padding:4px 0}',
    '.bad{color:#f90}h2{margin:24px 0 8px;border-bottom:1px solid #333}</style></head><body><h1>UI views</h1><p>docs/UI_VIEWS.md describes each view. Click a picture for full size.</p>')
foreach ($grp in ($list | Group-Object group)) {
    $html += "<h2>$($grp.Name)</h2><div class=`"g`">"
    foreach ($r in $grp.Group) {
        $cls = if ($r.ok -eq 'ok') { '' } else { ' class="bad"' }
        $html += "<figure><a href=`"$($r.view).png`"><img src=`"$($r.view).png`" loading=`"lazy`"></a><figcaption$cls><b>$($r.view)</b> $($r.ini -replace 'mainmenu\.ini,?', '') $($r.problems)</figcaption></figure>"
    }
    $html += '</div>'
}
($html + '</body></html>') -join "`n" | Set-Content (Join-Path $Out 'index.html') -Encoding UTF8
Write-Host "contact sheet: $(Join-Path $Out 'contact_sheet.png'), gallery: $(Join-Path $Out 'index.html')"
