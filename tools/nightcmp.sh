#!/bin/bash
# usage: tools/nightcmp.sh tag "h,m" Location [extra godot args ...]: one screenshot game/nc_<tag>_<loc>.png + mean luminance (whole frame)
tag=$1; t=$2; loc=$3; shift 3
extra=""; for a in "$@"; do extra="$extra;$a"; done
tools/locked.sh powershell -ExecutionPolicy Bypass -File tools/godot_args.ps1 -Grep 'errors\]|SHADER' -ArgText "--ctl=Quick_Load@200;--call=SetCurrentTime($t)@300;--call=DoReloadCharacterToLocation($loc,reload,reload1)@400$extra;--shot-frame=${SHOTF:-2200}" -Resolution ${RES:-1280x720} -ShotName nc_${tag}_${loc}.png -Timeout 300 -Max 3
echo -n "$tag $loc: "; python tools/png_mean.py game/nc_${tag}_${loc}.png
