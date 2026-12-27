#!/bin/bash
# A lagged player fells a tree, cuts it up, breaks a boulder and picks things up while another watches.
# The server is then killed and restarted. All three must have exactly the same world.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-7891}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --start 1 --shortcuts --build-anywhere --world "$W" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; disown $SERVER; ready "$T/server$1.log"; }
play() { timeout 90 "$G" $([ -n "$PICTURES" ] && [ $1 = cutter ] || echo --headless) --path game -- --autopilot --role "$1" --name "$1" --port "$2" ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
serve 1
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
sleep 0.5
play witness $PORT & A=$!
play cutter $((PORT+1)); B=$?
wait $A; A=$?
kill -9 $SERVER; sleep 0.5
serve 2
play after $PORT; C=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use'
[ "$A$B$C" = 000 ] && [ "$(grep -ho 'world=[0-9a-f]*' "$T"/{witness,cutter,after}.log | sort -u | wc -l)" = 1 ] \
  && echo "PASS: everyone has the same world" || { echo "FAIL (witness=$A cutter=$B after=$C)"; exit 1; }
