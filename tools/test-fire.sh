#!/bin/bash
# Two lagged players on a server whose minutes are much shorter: one picks and eats a plant, survives a night on a
# mountain beside a fire, and freezes once it goes out. The other sees the plant grow back and warms up at that fire.
# With PICTURES set to a folder, takes pictures of plants and fires instead.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-7971}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
mkdir "$T/data"; cp game/data/*.json "$T/data"
if [ -z "$PICTURES" ]; then
  # A night of 45 seconds
  for rule in day:3 food:2 expose:0.1 recover:0.05 exposed:0.2 regrow:0.5 start:0.15; do
    sed -i "s/\"${rule%:*}Minutes\": [0-9.]*/\"${rule%:*}Minutes\": ${rule#*:}/" "$T/data/rules.json"
  done
  sed -i 's/"burnMinutes": 3/"burnMinutes": 0.1/' "$T/data/items.json"
fi
"$G" --headless --path game -- --server --map testland --tame --start 1 --shortcuts --time 0.65 --data "$W/data" --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
play() { timeout 100 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role "$1" --name "$1" --port "$2" ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
if [ -n "$PICTURES" ]; then
  play fireside $PORT; A=$?; grep -E 'RESULT|PROBLEM|ERROR' "$T/fireside.log" | head -20; exit $A
fi
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
sleep 0.5
play neighbor $((PORT+1)) & N=$!
play camper $((PORT+1)); A=$?
wait $N; B=$?
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-300 | head -20
[ "$A$B" = 00 ] && echo "PASS: a fire carries someone through a mountain night, and plants grow back" || { echo "FAIL (camper=$A neighbor=$B)"; exit 1; }
