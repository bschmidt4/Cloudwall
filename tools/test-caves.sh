#!/bin/bash
# Two lagged players explore a natural cave: one walks through all of it, the other mines a vein. The server is killed and
# started again, and someone else finds the same cave with less stone in that vein.
# With PICTURES set to a folder, opens a window for the explorer and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8191}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
mkdir "$T/data"; cp game/data/*.json "$T/data"
sed -i 's/"richStones": [0-9.]*/"richStones": 40/' "$T/data/rules.json"
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --start 0 --shortcuts --time 0.3 --data "$W/data" --world "$W/world.db" --port $PORT >> "$T/server.log" 2>&1 & S=$!; disown $S; }
play() { timeout 170 "$G" $([ -n "$PICTURES" ] && [ $1 != successor ] || echo --headless) --path game -- --autopilot --role "$1" --name "$1" --cave "$CAVE" --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES/$1"} > "$T/$1.log" 2>&1; }
[ -n "$PICTURES" ] && mkdir -p "$PICTURES/explorer" "$PICTURES/prospector"
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
serve; ready "$T/server.log"
caves() { grep -o 'cave at .*' "$T/server.log" | cut -d' ' -f3; }
FIRST=$(caves); N=$(echo "$FIRST" | wc -l); CAVE=$(echo "$FIRST" | sed -n "${NUMBER:-1}p")
play explorer & F=$!
play prospector; A=$?
wait $F; B=$?
kill -9 $S; sleep 0.5
: > "$T/server.log"; serve; ready "$T/server.log"
play successor; C=$?
kill $S 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400 | head -20
[ "$A$B$C" = 000 ] && [ "$N" -ge 3 ] && [ "$(caves)" = "$FIRST" ] && [ "$(grep -ho 'ground=[0-9a-f]*' "$T"/*.log | sort -u | wc -l)" = 1 ] && echo "PASS: $N caves, and everyone sees the same one" || { echo "FAIL (prospector=$A explorer=$B successor=$C caves=$N)"; exit 1; }
