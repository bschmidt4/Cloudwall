#!/bin/bash
# One lagged player plants a bed of roots and catches fish while another watches. The server is killed and started again,
# and the roots are still there, get ripe, and can be harvested. Everything grows and bites much faster than usual.
# With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8041}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
mkdir "$T/data"; cp game/data/*.json "$T/data"
sed -i 's/"growMinutes": [0-9.]*/"growMinutes": 0.8/; s/"shortestWait": [0-9.]*/"shortestWait": 2/; s/"longestWait": [0-9.]*/"longestWait": 4/' "$T/data/rules.json"
serve() { "$G" --headless --path game -- --server --map testland --tame --start 0 --shortcuts --time 0.3 --data "$W/data" --world "$W/world.db" --port $PORT >> "$T/server.log" 2>&1 & S=$!; disown $S; }
play() { timeout 100 "$G" $([ -n "$PICTURES" ] && [ $1 != friend ] || echo --headless) --path game -- --autopilot --role "$1" --name "$2" --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
serve; ready "$T/server.log"
play friend friend & F=$!
play gardener gardener; A=$?
wait $F; B=$?
# Long enough to be saved
sleep 3; kill -9 $S; sleep 1
serve; ready "$T/server.log" 2
play harvester gardener; C=$?
kill $S 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-300 | head -20
[ "$A$B$C" = 000 ] && echo "PASS: a garden grows, also through a restart, and fish can be caught" || { echo "FAIL (gardener=$A friend=$B harvester=$C)"; exit 1; }
