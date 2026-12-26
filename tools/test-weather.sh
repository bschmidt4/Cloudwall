#!/bin/bash
# Two lagged players see the same rain begin. Only the one outside the house gets wet, until the other comes out too.
# With PICTURES set to a folder, opens windows and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8071}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --start 0 --shortcuts --time 0.3 --weather clear --pieces 60 --no-doors --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 &
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
ready "$T/server.log"
play() { timeout 100 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role "$1" --name "$1" --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
play sheltered & F=$!
play rained; A=$?
wait $F; B=$?
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-300 | head -20
[ "$A$B" = 00 ] && [ "$(grep -ho 'began=[1-9][0-9]*' "$T"/{rained,sheltered}.log | sort | uniq -c | awk '{print $1}')" = 2 ] \
  && echo "PASS: everyone sees the same rain, and only who is outside gets wet" || { echo "FAIL (rained=$A sheltered=$B)"; exit 1; }
