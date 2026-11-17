#!/bin/bash
# usage: tools/poolaudit_run.sh Loc1 Loc2 ...  -> game/poolaudit_<loc>.log for each (night 23:00), then tools/pool_audit.py over them
cd "$(dirname "$0")/.."
logs=""
for loc in "$@"; do
  SEADOGS_POOLAUDIT=1 SEADOGS_GLOWLIST=1 tools/locked.sh powershell -ExecutionPolicy Bypass -File tools/godot_args.ps1 -Grep 'xxxx' -ArgText "--ctl=Quick_Load@200;--call=SetCurrentTime(23,0)@300;--call=DoReloadCharacterToLocation($loc,reload,reload1)@400;--shot-frame=1000" -ShotName pa.png -Timeout 200 -Max 1 > /dev/null
  grep -a "poolaudit\]\|glowlist\]" game/tool_run.log > game/poolaudit_$loc.log
  logs="$logs game/poolaudit_$loc.log"
done
python tools/pool_audit.py $logs
