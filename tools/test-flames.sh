#!/bin/bash
# One lagged player makes a campfire, roasts meat beside it, lights an arrow at it, sets a meadow on fire, and rides the hot air
# above it up with a glider. With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8611}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --start 0 --shortcuts --time ${TIME:-0.3} --weather clear --no-caves --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
sleep 1
timeout 110 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role burner --name ann --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/burner.log" 2>&1; A=$?
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400 | head -30
[ "$A" = 0 ] && echo "PASS: an arrow lit at a campfire sets the grass on fire, hot air lifts a glider, and meat roasts" || { echo "FAIL (burner=$A)"; exit 1; }
