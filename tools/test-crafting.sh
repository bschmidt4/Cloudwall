#!/bin/bash
# A lagged player with nothing works their way up to a workbench, saws a log there and mends their axe.
# The server is then killed and restarted, and a visitor must find exactly the same world.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-7951}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --start 1 --shortcuts --world "$W" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; disown $SERVER; ready "$T/server$1.log"; }
play() { timeout 110 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role "$1" --name "$1" --port "$2" ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
serve 1
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
sleep 0.5
play maker $((PORT+1)); A=$?
sleep 2.5
kill -9 $SERVER; sleep 0.5
serve 2
play visitor $PORT; B=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|advice|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use'
[ "$A$B" = 00 ] && [ "$(grep -ho 'world=[0-9a-f]*' "$T"/{maker,visitor}.log | sort -u | wc -l)" = 1 ] \
  && echo "PASS: a new player got to a workbench, and it is still there" || { echo "FAIL (maker=$A visitor=$B)"; exit 1; }
