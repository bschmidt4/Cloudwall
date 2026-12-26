#!/bin/bash
# With PICTURES set to a folder, opens windows and takes pictures as well.
# Two players, one of them lagged: one builds a stone wall, the other shoots them with a matchlock and the wall with a cannon.
# Cannons load fast here and stone is weak.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8201}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
mkdir "$T/data"; cp game/data/*.json "$T/data"
sed -i 's/"stone": 2000,/"stone": 400,/; s/"loadSeconds": 12/"loadSeconds": 3/' "$T/data/rules.json"
"$G" --headless --path game -- --server --map testland --tame --no-islands --weather clear --time 0.3 --start 0 --no-caves --shortcuts --data "$W/data" --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 & SERVER=$!
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
ready "$T/server.log"
play() { timeout 110 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $2 ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
play mark $PORT & N=$!
play gunner $((PORT+1)); B=$?
wait $N; A=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
[ "$A$B" = 00 ] && echo "PASS: guns and cannons load, hit and break walls" || { echo "FAIL (mark=$A gunner=$B)"; exit 1; }
