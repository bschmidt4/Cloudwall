#!/bin/bash
# Two players, one of them lagged: one builds a door and founds a clan, the other joins it and can only then open that door.
# After the server was killed that still holds, until they leave.
# With PICTURES set to a folder, opens windows and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8161}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map testland --tame --no-islands --weather clear --time 0.3 --start 0 --no-caves --shortcuts --world "$W" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; disown $SERVER; ready "$T/server$1.log"; }
play() { timeout 110 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role $1 --name $2 --port $3 ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
serve 1
play founder founder $PORT & N=$!
play recruit recruit $((PORT+1)); B=$?
wait $N; A=$?
# The world is saved every few seconds.
sleep 6; kill -9 $SERVER; sleep 0.5
serve 2; play defector recruit $((PORT+1)); C=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
[ "$A$B$C" = 000 ] && echo "PASS: members of a clan share what they build" || { echo "FAIL (founder=$A recruit=$B defector=$C)"; exit 1; }
