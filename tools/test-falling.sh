#!/bin/bash
# Two lagged players on an island that breaks loose: one stays on it and must be lost, the other runs off its edge and must glide away.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8281}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --weather clear --time 0.3 --start 0 --no-caves --shortcuts --island-seed 1 --falls-in 22 --world "$W" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
play() { timeout 120 "$G" --headless --path game -- --autopilot --role $1 --name $1 --port $((PORT+1)) > "$T/$1.log" 2>&1; }
play leaper & N=$!
play sinker; A=$?
wait $N; B=$?
grep -hE 'RESULT|PROBLEM|corrected by|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
[ "$A$B" = 00 ] && echo "PASS: whoever stays on a falling island is lost, and whoever jumps gets away" || { echo "FAIL (sinker=$A leaper=$B)"; exit 1; }
