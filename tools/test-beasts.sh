#!/bin/bash
# One lagged player fights a wild animal of each kind with a spear, going by what can be seen, while another looks on. Both must
# see the same animals fall. With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8091}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --start 0 --shortcuts --weather clear --time 0.3 --no-caves --tame --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
play() { timeout 150 "$G" $([ -n "$PICTURES" ] && [ $1 = slayer ] || echo --headless) --path game -- --autopilot --role "$1" --name "$2" --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
sleep 1
play bystander ben & F=$!
play slayer ann; A=$?
wait $F; B=$?
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected|\[hurt\]' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400 | head -40
SAME=$(grep -hoE 'killed=[^|]*' "$T"/*.log | sort -u | wc -l)
[ "$A$B$SAME" = 001 ] && echo "PASS: every kind of wild animal can be fought, and both saw the same ones fall" || { echo "FAIL (slayer=$A bystander=$B different=$SAME)"; exit 1; }
