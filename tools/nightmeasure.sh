#!/bin/bash
# usage: tools/nightmeasure.sh tag "hour,min" Location [frames]  -> screenshot game/nm_<tag>_<loc>.png + mean luminance
tag=$1; t=$2; loc=$3; fr=${4:-2400}
powershell -ExecutionPolicy Bypass -File tools/godot_args.ps1 -Grep 'errors\]|SHADER' -ArgText "--ctl=Quick_Load@200;--call=SetCurrentTime($t)@300;--call=DoReloadCharacterToLocation($loc,reload,reload1)@400;--shot-frame=$fr" -ShotName nm_${tag}_${loc}.png -Timeout 250 -Max 3
echo -n "$tag $loc: "; python tools/png_mean.py game/nm_${tag}_${loc}.png
