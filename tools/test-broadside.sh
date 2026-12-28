#!/bin/bash
# With PICTURES set to a folder, opens windows and takes pictures as well.
# Two ships in the air. Someone with 100 ms of lag shoots a hole into the side of the other one and into two of its balloons with a cannon, and whoever is on that repairs them
# before it sinks to the ground. Then a mooring post tells them where it is. Cannons load fast here and hurt more.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8401}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
mkdir "$T/data"; cp game/data/*.json "$T/data"
sed -i 's/"damage": 400, "speed": 80/"damage": 550, "speed": 80/; s/"loadSeconds": 12/"loadSeconds": 3/; s/"cannonsOnShips": 3/"cannonsOnShips": 1/; s/"splinters": 0.25/"splinters": 0/' "$T/data/rules.json"
"$G" --headless --path game -- --server --map testland --tame --no-islands --weather clear --time 0.3 --start 0 --no-caves --shortcuts --broadside --data "$W/data" --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log" || exit 1
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
play() { timeout 115 "$G" $([ -n "$PICTURES" ] && echo --position 2000,50 || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $2 ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
play carpenter $PORT & N=$!
play broadsider $((PORT+1)); B=$?
wait $N; A=$?
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-500
[ "$A$B" = 00 ] && echo "PASS: ships are shot down and saved" || { echo "FAIL (carpenter=$A broadsider=$B)"; exit 1; }
