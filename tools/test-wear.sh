#!/bin/bash
# Two lagged players each build a wall where wood lasts less than a minute. One of them repairs theirs, and only that one
# is still there in the end. The server is killed and started again, and nobody looks after it any more.
# With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8081}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
mkdir "$T/data"; cp game/data/*.json "$T/data"
sed -i 's/"woodDays": [0-9.]*/"woodDays": 0.0005/; s/"bareDays": [0-9.]*/"bareDays": 0.0005/' "$T/data/rules.json"
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --start 0 --shortcuts --time 0.3 --data "$W/data" --world "$W/world.db" --port $PORT >> "$T/server.log" 2>&1 & S=$!; disown $S; }
play() { timeout 110 "$G" $([ -n "$PICTURES" ] && [ $1 = mender ] || echo --headless) --path game -- --autopilot --role "$1" --name "$1" --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
serve; ready "$T/server.log"
play neglecter & F=$!
play mender; A=$?
wait $F; B=$?
kill -9 $S; sleep 0.5
serve; ready "$T/server.log" 2
play returner; C=$?
kill $S 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-300 | head -20
[ "$A$B$C" = 000 ] && echo "PASS: only what someone repairs lasts" || { echo "FAIL (mender=$A neglecter=$B returner=$C)"; exit 1; }
