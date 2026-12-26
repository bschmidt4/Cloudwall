#!/bin/bash
# An archer with 100 ms of lag shoots at a runner, first right at them and then as far ahead as the arrow needs, then at a shield, and
# picks an arrow up again. With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8071}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --start 0 --shortcuts --time 0.3 --no-caves --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
play() { timeout 100 "$G" $([ -n "$PICTURES" ] && [ $1 = archer ] || echo --headless) --path game -- --autopilot --role "$1" --name "$2" --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
sleep 1
play runner ann & F=$!
play archer ben; B=$?
wait $F; A=$?
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected|\[hurt\]' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400 | head -40
# Both must have seen the same arrows hit.
SAME=$(grep -hoE ' hits=[0-9]+ blocked=[0-9]+' "$T"/*.log | sort -u | wc -l)
[ "$A$B$SAME" = 001 ] && echo "PASS: arrows hit a runner who was led, a shield stops them, and they can be picked up again" || { echo "FAIL (runner=$A archer=$B different=$SAME)"; exit 1; }
