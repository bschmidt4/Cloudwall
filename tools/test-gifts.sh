#!/bin/bash
# A lagged player eats strange fruits until they have had every power there is, and uses each once, while another stands in front of them.
# With PICTURES set to a folder, opens windows and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8231}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --no-islands --weather clear --time 0.3 --start 0 --no-caves --shortcuts --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 & SERVER=$!
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
ready "$T/server.log"
play() { timeout 200 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $2 --sounds "$W/$1.wav" ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
play fruitwatcher $PORT & N=$!
play eater $((PORT+1)); B=$?
wait $N; A=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|\[gifts\]|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
heard "$T/eater.log" spell-fire spell-wind spell-pull spell-quake spell-stone spell-light spell-leap spell-water spell-heal spell-jump ward-rises ui-strong || B=2
[ "$A$B" = 00 ] && echo "PASS: strange fruits teach what they should" || { echo "FAIL (fruitwatcher=$A eater=$B)"; exit 1; }
