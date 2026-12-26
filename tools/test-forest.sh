#!/bin/bash
# Two lagged players see an acorn become a tree that is solid and can be felled. The server is killed and started again,
# and the next seedling is still there and grows up. Trees grow much faster than usual.
# With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8051}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
mkdir "$T/data"; cp game/data/*.json "$T/data"
sed -i 's/"growHours": [0-9.]*/"growHours": 0.005/' "$T/data/rules.json"
serve() { "$G" --headless --path game -- --server --map testland --tame --start 0 --shortcuts --time 0.3 --data "$W/data" --world "$W/world.db" --port $PORT >> "$T/server.log" 2>&1 & S=$!; disown $S; }
play() { timeout 100 "$G" $([ -n "$PICTURES" ] && [ $1 != ranger ] || echo --headless) --path game -- --autopilot --role "$1" --name "$2" --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
serve; ready "$T/server.log"
play ranger ranger & F=$!
play planter planter; A=$?
wait $F; B=$?
# Long enough to be saved
sleep 3; kill -9 $S; sleep 1
serve; ready "$T/server.log" 2
play forester planter; C=$?
kill $S 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-300 | head -20
[ "$A$B$C" = 000 ] && echo "PASS: trees grow back, also through a restart" || { echo "FAIL (planter=$A ranger=$B forester=$C)"; exit 1; }
