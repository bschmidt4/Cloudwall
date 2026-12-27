#!/bin/bash
# A lagged player throws a grapple at something high near the start, is pulled up, hangs, swings and jumps off, and then does the same on
# a drifting island. Another one must see the rope. With PICTURES set to a folder, opens windows and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8291}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --weather clear --time 0.3 --start 0 --no-caves --shortcuts --island-seed 4 --world "$W" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
play() { timeout 120 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
play belayer & N=$!
sleep 1
play grappler; A=$?
wait $N; B=$?
grep -hE "RESULT|PROBLEM|corrected by|${SHOW:-ERROR:}|ERROR:|Exception|^ +at Cloudwall|disconnected" "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-600
[ "$A$B" = 00 ] && echo "PASS: the grapple pulls people up and lets them swing, on land and on an island" || { echo "FAIL (grappler=$A belayer=$B)"; exit 1; }
