#!/bin/bash
# A lagged player drops all sorts of things on a meadow and on a drifting island. Each must fall, turn over and come to lie on the ground.
# Also checks that every model is as large as what the server moves. With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8261}"
[ -n "$PICTURES" ] && mkdir -p "$PICTURES"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --measure > "$T/measure.log" 2>&1 & M=$!
"$G" --headless --path game -- --server --map testland --tame --weather clear --time 0.3 --start 0 --no-caves --shortcuts --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 & SERVER=$!
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
ready "$T/server.log"
timeout 230 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role dropper --name dropper --port $((PORT+1)) --sounds "$W/dropper.wav" ${PICTURES:+--pictures "$PICTURES"} > "$T/dropper.log" 2>&1; A=$?
wait $M; B=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|"lies"|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
heard "$T/dropper.log" land take-metal take-stone take-wood || A=2
[ "$A$B" = 00 ] && echo "PASS: what is dropped falls and lies there as it is" || { echo "FAIL (dropper=$A measure=$B)"; exit 1; }
