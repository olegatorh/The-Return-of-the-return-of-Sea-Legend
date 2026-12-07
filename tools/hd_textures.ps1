# Makes port\hd_textures: AI-upscaled copies of the original textures (the originals in RESOURCE stay untouched).
# Pipeline: tools\tx2png.py (.tx -> PNG) -> Real-ESRGAN ncnn-vulkan x4 (third_party\realesrgan, BSD-3, approved download 2026-12-07)
# -> ffmpeg lanczos down to $Scale x the original size -> hd_textures\<folder>\<name>.tga.png. The game loads them in GameAssets.HdImage
# (settings.ini [game] HdTextures = 0 or env SEADOGS_NOHD=1 turns them off).
# usage: powershell -ExecutionPolicy Bypass -File tools\hd_textures.ps1 [-Folders characters,ships,root,root_big,WorldMap,...] [-Scale 2] [-SkipUpscale]
param([string[]]$Folders = @('characters', 'ships'), [int]$Scale = 2, [switch]$SkipUpscale)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$tex = Join-Path (Split-Path $root -Parent) 'RESOURCE\Textures'
$esr = Join-Path $root 'third_party\realesrgan\realesrgan-ncnn-vulkan.exe'
if (-not (Test-Path $esr)) { throw "Real-ESRGAN missing: $esr" }
foreach ($d in $Folders) {
    # 'root' = the location textures lying directly in RESOURCE\Textures, 128..512 px; 'root_big' = the same, 1024..2048 px (picked by tools\hd_select.py)
    $isRoot = $d -eq 'root' -or $d -eq 'root_big'
    $src = Join-Path $root "hd_work\src\$d"; $x4 = Join-Path $root "hd_work\x4\$d"
    $out = if ($isRoot) { Join-Path $root 'hd_textures' } else { Join-Path $root "hd_textures\$d" }
    New-Item -ItemType Directory -Force $src, $x4, $out | Out-Null
    if ($d -eq 'root_big') { python -I (Join-Path $root 'tools\hd_select.py') $tex $src 1024 2048 }
    elseif ($isRoot) { python -I (Join-Path $root 'tools\hd_select.py') $tex $src }
    else { python -I (Join-Path $root 'tools\tx2png.py') (Join-Path $tex $d) $src }
    # through cmd: PowerShell 5.1 with ErrorActionPreference Stop turns the upscaler's progress lines on stderr into a terminating error
    # the upscaler reads one folder (not its subfolders): run it on every folder that has PNGs (WorldMap\Sea\Ani ...)
    $dirs = @(Get-ChildItem $src -Recurse -Directory | ForEach-Object { $_.FullName }) + @($src)
    foreach ($sd in $dirs) {
        if (-not (Get-ChildItem $sd -Filter *.png | Select-Object -First 1)) { continue }
        $sub = $sd.Substring($src.Length).TrimStart('\')
        $xd = if ($sub) { Join-Path $x4 $sub } else { $x4 }
        $xd = $xd.TrimEnd('\'); New-Item -ItemType Directory -Force $xd | Out-Null      # no trailing backslash: before the closing quote it would escape it
        if (-not $SkipUpscale) { cmd /c "`"$esr`" -i `"$sd`" -o `"$xd`" -n realesrgan-x4plus -f png >nul 2>&1" }
    }
    $n = 0
    foreach ($f in Get-ChildItem $src -Filter *.png -Recurse) {
        $relp = $f.FullName.Substring($src.Length).TrimStart('\')
        $big = Join-Path $x4 $relp
        if (-not (Test-Path $big)) { Write-Host "no upscale: $relp"; continue }
        $dst = Join-Path $out $relp; New-Item -ItemType Directory -Force (Split-Path $dst -Parent) | Out-Null
        $wh = (& ffprobe -v error -show_entries stream=width,height -of csv=p=0 $f.FullName).Split(',')
        $w = [int]$wh[0] * $Scale; $h = [int]$wh[1] * $Scale
        & ffmpeg -v error -y -i $big -vf "scale=${w}:${h}:flags=lanczos,format=rgba" $dst
        $n++
    }
    Write-Host "$d : $n textures -> $out"
}
