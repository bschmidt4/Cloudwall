#!/bin/bash
# Two lagged players fight, first where that does nothing and then where it does. The loser's things are left behind. Then a
# log knocks one of them down, and the other falls off a cliff.
# With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8041}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --start 0 --shortcuts --time 0.3 --no-caves --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
play() { timeout 150 "$G" $([ -n "$PICTURES" ] && [ $1 = rival ] || echo --headless) --path game -- --autopilot --role "$1" --name "$2" --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
sleep 1
play fighter ann & F=$!
play rival ben; B=$?
wait $F; A=$?
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected|\[hurt\]' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-300 | head -60
[ "$A$B" = 00 ] && echo "PASS: blows, logs and falls hurt, and both sides agree on who won" || { echo "FAIL (fighter=$A rival=$B)"; exit 1; }
