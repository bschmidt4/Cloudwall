#!/bin/bash
# Two lagged players dig tunnels from a cellar together, and take stone from a vein. The server is killed and started again,
# and a stranger walks through the same tunnels but may not dig there.
# With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8181}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
mkdir "$T/data"; cp game/data/*.json "$T/data"
sed -i 's/"blockHits": [0-9.]*/"blockHits": 8/' "$T/data/rules.json"
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --start 0 --shortcuts --time 0.3 --data "$W/data" --world "$W/world.db" --port $PORT >> "$T/server.log" 2>&1 & S=$!; disown $S; }
play() { timeout 170 "$G" $([ -n "$PICTURES" ] && [ $1 = miner ] || echo --headless) --path game -- --autopilot --role "$1" --name "$1" --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
serve; ready "$T/server.log"
play mate & F=$!
play miner; A=$?
wait $F; B=$?
kill -9 $S; sleep 0.5
serve; ready "$T/server.log" 2
play heir; C=$?
kill $S 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400 | head -20
[ "$A$B$C" = 000 ] && [ "$(grep -ho 'ground=[0-9a-f]*' "$T"/*.log | sort -u | wc -l)" = 1 ] && echo "PASS: everyone has the same tunnels" || { echo "FAIL (miner=$A mate=$B heir=$C)"; exit 1; }
