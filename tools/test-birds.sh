#!/bin/bash
# A lagged player has a tame flying animal. It must fly up into a tree by itself, come down when they whistle into the microphone but not when
# they hum, let them get on, follow them, and come when they press a key. With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8621}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --no-islands --no-caves --weather clear --time 0.3 --start 0 --shortcuts --world "$W" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
timeout 150 "$G" $([ -n "$PICTURES" ] || echo --headless) --audio-driver Dummy --path game ${PICTURES:+--position 2000,50} -- --autopilot --role falconer --name falconer --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/falconer.log" 2>&1; A=$?
grep -hE '\[bird\]|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-600
[ $A = 0 ] && echo "PASS: a tame flyer stays close, sits high up and comes when called" || { echo "FAIL ($A)"; exit 1; }
