#!/bin/bash
# A lagged player glides off the cliffs, gets hold of a wild animal that flies, holds on until it gives in, crosses to an island far out, gets
# off and on again there, and flies home. Another one must see them on it. With PICTURES set to a folder, opens windows and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8321}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --weather clear --time 0.3 --start 0 --no-caves --shortcuts --island-seed ${SEED:-59} --world "$W" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
play() { timeout 300 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
play groundling & N=$!
play tamer; A=$?
wait $N; B=$?
grep -hE "RESULT|PROBLEM|corrected by|${SHOW:-ERROR:}|ERROR:|Exception|^ +at Cloudwall|disconnected" "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-600
[ "$A$B" = 00 ] && echo "PASS: won over a wild flyer, crossed to an island far out and came home" || { echo "FAIL (tamer=$A groundling=$B)"; exit 1; }
