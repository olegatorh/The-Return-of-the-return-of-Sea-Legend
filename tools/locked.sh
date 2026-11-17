#!/bin/bash
# runs the given command while holding port/.agentlock (several agents share one working tree: one build / Godot run at a time)
cd "$(dirname "$0")/.."
if [ -d .agentlock ] && [ -n "$(find .agentlock -maxdepth 0 -mmin +30 2>/dev/null)" ]; then rmdir .agentlock 2>/dev/null; fi
until mkdir ".agentlock" 2>/dev/null; do sleep 20; done
trap 'rmdir .agentlock 2>/dev/null' EXIT
"$@"
