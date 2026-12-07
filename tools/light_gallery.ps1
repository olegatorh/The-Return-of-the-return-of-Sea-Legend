# Lighting gallery: fixed reference scenes (same place, camera, hour, mods every time) rendered off-screen, and one contact sheet "approved | now" per scene,
# so the owner can answer per number ("3 - too dark, 5 - ok").
#
#   powershell -ExecutionPolicy Bypass -File tools\light_gallery.ps1                 # render all scenes, build light_gallery\sheet.png
#   powershell -ExecutionPolicy Bypass -File tools\light_gallery.ps1 -Only 1,4       # only these scenes (the others keep their last picture)
#   powershell -ExecutionPolicy Bypass -File tools\light_gallery.ps1 -Approve        # the current pictures become the approved ones (no rendering)
#   powershell -ExecutionPolicy Bypass -File tools\light_gallery.ps1 -Approve -Only 3
#   powershell -ExecutionPolicy Bypass -File tools\light_gallery.ps1 -List           # the scene list
#   -Env 'SEADOGS_OLDPOOLS=1'   extra environment for this render (A/B of a switch)
#
# Pictures: light_gallery\now\NN_name.png, light_gallery\approved\NN_name.png, sheet: light_gallery\sheet.png (git-ignored).
# A new scene: add a line to $Scenes (a place the owner reported, e.g. the "gallery:" line of an F8 report, reports\<time>\state.txt: see docs/TESTING.md).
param([string]$Only = "", [switch]$Approve, [switch]$List, [string[]]$Env = @(), [int]$Timeout = 300)

$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'light_gallery'
$nowDir = Join-Path $out 'now'; $okDir = Join-Path $out 'approved'
New-Item -ItemType Directory -Force $nowDir, $okDir | Out-Null

$load = '--ctl=Quick_Load@200'
$ship = '--call=initTutMainCharacterShip()@300'
# number, name, mods, hook arguments (semicolon separated, as tools\godot_args.ps1 takes them)
$Scenes = @(
    @{ N = 1;  Name = 'deck_lantern_close'; Mods = 'sea_lights'; Args = "$load;--call=SetCurrentTime(23,0)@250;$ship;--call=DoReloadCharacterToLocation(BOARDING_U_T6,goto,goto1)@400;--at=-6.8,3.5,-6.9,3.14@700;--camdist=3;--shot-frame=1400" }
    @{ N = 2;  Name = 'deck_lantern_door';  Mods = 'sea_lights'; Args = "$load;--call=SetCurrentTime(23,0)@250;$ship;--call=DoReloadCharacterToLocation(BOARDING_U_T6,goto,goto1)@400;--at=-6.1,3.5,-5.6,3.14@700;--camdist=3;--shot-frame=1400" }
    @{ N = 3;  Name = 'deck_upper_night';   Mods = 'sea_lights'; Args = "$load;--call=SetCurrentTime(23,0)@250;$ship;--call=DoReloadCharacterToLocation(BOARDING_U_T6,goto,goto1)@400;--at=-4.6,3.5,0.2,0@700;--camdist=2.5;--shot-frame=1400" }
    @{ N = 4;  Name = 'captain_cabin';      Mods = 'sea_lights'; Args = "$load;--call=SetCurrentTime(23,0)@250;$ship;--call=DoReloadCharacterToLocation(My_Cabin,reload,reload1)@400;--at=-1.5,8.5,0.2,1.57@700;--camdist=2.5;--shot-frame=1300" }
    @{ N = 5;  Name = 'tavern_counter';     Mods = '';           Args = "$load;--call=SetCurrentTime(21,0)@250;--call=DoReloadCharacterToLocation(QC_Tavern,reload,reload1)@400;--at=1.9,0,-0.9,0@700;--camdist=2.5;--shot-frame=1300" }
    @{ N = 6;  Name = 'tavern_hall';        Mods = '';           Args = "$load;--call=SetCurrentTime(21,0)@250;--call=DoReloadCharacterToLocation(QC_Tavern,reload,reload1)@400;--at=-3.0,0,0.5,1.57@700;--camdist=2.5;--shot-frame=1300" }
    @{ N = 7;  Name = 'port_night';         Mods = '';           Args = "$load;--call=SetCurrentTime(21,0)@320;--call=DoReloadCharacterToLocation(QC_port,reload,reload1)@500;--shot-frame=1500" }
    @{ N = 8;  Name = 'port_day';           Mods = '';           Args = "$load;--call=SetCurrentTime(12,0)@320;--call=DoReloadCharacterToLocation(QC_port,reload,reload1)@500;--shot-frame=1500" }
    @{ N = 9;  Name = 'sea_day';            Mods = '';           Args = "$load;--call=SetCurrentTime(12,0)@250;$ship;--call=SetPlayerShipLocation(184)@320;--goto=reload.reload1@400;--ctl=ChrAction@450;--sail=+1@700;--seapos=-681,-42,4.71@800;--shot-frame=1500" }
    @{ N = 10; Name = 'sea_night_lights';   Mods = 'sea_lights'; Args = "$load;--call=SetCurrentTime(22,0)@250;$ship;--call=SetPlayerShipLocation(184)@320;--goto=reload.reload1@400;--ctl=ChrAction@450;--sail=+1@700;--seapos=-681,-42,4.71@800;--shot-frame=1500" }
    @{ N = 11; Name = 'deck_u24_night';     Mods = 'sea_lights'; Args = "$load;--call=SetCurrentTime(23,13)@250;$ship;--call=DoReloadCharacterToLocation(BOARDING_U_D2_D1_C_T24,goto,goto1)@400;--at=-14.33,3.29,-7.26,-1.98@700;--camdist=3;--shot-frame=1400" }
)

function File-Of($s) { '{0:00}_{1}.png' -f $s.N, $s.Name }
$onlyN = @($Only -split "[,; ]+" | Where-Object { $_ } | ForEach-Object { [int]$_ })
$sel = if ($onlyN.Count) { $Scenes | Where-Object { $onlyN -contains $_.N } } else { $Scenes }

if ($List) { $Scenes | ForEach-Object { '{0,2}  {1,-20} mods={2}' -f $_.N, $_.Name, $_.Mods }; return }

if ($Approve) {
    foreach ($s in $sel) {
        $f = File-Of $s
        if (Test-Path "$nowDir\$f") { Copy-Item "$nowDir\$f" "$okDir\$f" -Force; Write-Host "approved $f" }
    }
    return
}

# ---- render
$saved = @{}
foreach ($kv in $Env) { $k, $v = $kv -split '=', 2; $saved[$k] = [Environment]::GetEnvironmentVariable($k); [Environment]::SetEnvironmentVariable($k, $v) }
$t0 = Get-Date
foreach ($s in $sel) {
    $f = File-Of $s
    $env:SEADOGS_MODS = $s.Mods; $env:SEADOGS_MODCFG = ''
    $shot = Join-Path $nowDir $f
    Remove-Item $shot -ErrorAction SilentlyContinue
    Write-Host ("[{0:00}] {1} ..." -f $s.N, $s.Name) -NoNewline
    $log = & powershell -ExecutionPolicy Bypass -File "$root\tools\godot_args.ps1" -ArgText $s.Args -Grep '\[errors\]|SHADER ERROR|Exception|TIMEOUT' -Max 5 -Timeout $Timeout -ShotName $shot -LogName ('gallery_{0:00}' -f $s.N)
    if (Test-Path $shot) { Write-Host ' ok' } else { Write-Host ' NO PICTURE' -ForegroundColor Yellow }
    $log | ForEach-Object { Write-Host "     $_" }
}
$env:SEADOGS_MODS = ''
foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k]) }
Write-Host ("rendered {0} scene(s) in {1:0} s" -f @($sel).Count, ((Get-Date) - $t0).TotalSeconds)

# ---- contact sheet: one row per scene, "approved | now", 640x360 each, the number and name on the row
Add-Type -AssemblyName System.Drawing
$W = 640; $H = 360; $lab = 30
$rows = @($Scenes | Where-Object { Test-Path (Join-Path $nowDir (File-Of $_)) })
if ($rows.Count -eq 0) { Write-Host 'no pictures'; return }
$sheet = New-Object System.Drawing.Bitmap ($W * 2 + 12), (($H + $lab) * $rows.Count + 40)
$g = [System.Drawing.Graphics]::FromImage($sheet)
$g.Clear([System.Drawing.Color]::FromArgb(24, 24, 24))
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$font = New-Object System.Drawing.Font('Segoe UI', 14, [System.Drawing.FontStyle]::Bold)
$small = New-Object System.Drawing.Font('Segoe UI', 11)
$white = [System.Drawing.Brushes]::White; $grey = [System.Drawing.Brushes]::Gray
$g.DrawString('approved (before)', $small, $grey, 8, 10); $g.DrawString('now (after)', $small, $grey, $W + 20, 10)
$y = 40
foreach ($s in $rows) {
    $f = File-Of $s
    $g.DrawString(('{0}.  {1}   {2}' -f $s.N, $s.Name, $(if ($s.Mods) { "[$($s.Mods)]" } else { '' })), $font, $white, 8, $y + 2)
    $y += $lab
    foreach ($side in 0, 1) {
        $p = if ($side -eq 0) { Join-Path $okDir $f } else { Join-Path $nowDir $f }
        $x = 4 + $side * ($W + 4)
        if (Test-Path $p) { $img = [System.Drawing.Image]::FromFile($p); $g.DrawImage($img, $x, $y, $W, $H); $img.Dispose() }
        else { $g.DrawString('(none approved yet)', $small, $grey, $x + 10, $y + 10) }
    }
    $y += $H
}
$g.Dispose()
$sheetPath = Join-Path $out 'sheet.png'
$sheet.Save($sheetPath, [System.Drawing.Imaging.ImageFormat]::Png); $sheet.Dispose()
Write-Host "sheet: $sheetPath"
