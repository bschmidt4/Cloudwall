#!/bin/bash
# Two players, one of them lagged, build a two-story house over a cellar. One then walks through all of it.
# The server is killed and restarted, and a stranger must find exactly the same house and be unable to change it.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-7971}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --start 0 --shortcuts --world "$W" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; disown $SERVER; ready "$T/server$1.log"; }
play() { timeout 170 "$G" $([ -n "$PICTURES" ] && [ "$1" = builder ] || echo --headless) --path game -- --autopilot --role "$1" --name "$1" --port "$2" ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
serve 1
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
sleep 0.5
play helper $PORT & H=$!
play builder $((PORT+1)); A=$?
kill -9 $SERVER; sleep 0.5
kill $H 2>/dev/null
serve 2
play guest $PORT; C=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|^ +at Cloudwall|\[server\] st' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use'
[ "$A$C" = 00 ] && [ "$(grep -ho 'world=[0-9a-f]*' "$T"/{builder,guest}.log | sort -u | wc -l)" = 1 ] \
  && echo "PASS: the house is the same after a restart" || { echo "FAIL (builder=$A guest=$C)"; exit 1; }
