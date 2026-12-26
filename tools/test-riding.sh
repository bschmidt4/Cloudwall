#!/bin/bash
# On the full mainland, a lagged player rows a boat with someone else in it, tames a horse, gallops, follows a road and pulls a cart with it.
# The server is then killed and restarted, and someone looks for the horse, the cart and the boat. With PICTURES set to a folder, it takes some.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8251}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map mainland --tame --weather clear --time 0.4 --start 0 --shortcuts --world "$W" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; disown $SERVER; ready "$T/server$1.log"; }
play() { timeout 200 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role "$1" --name "$1" --port "$2" ${PICTURES:+--pictures "$PICTURES"} "${@:3}" > "$T/$1.log" 2>&1; }
serve 1
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
sleep 0.5
play passenger $PORT & A=$!
play rower $((PORT+1)); B=$?
wait $A; A=$?
sleep 7
kill -9 $SERVER; sleep 0.5
serve 2
play stabler $PORT --left "$(grep -oP 'LEFT \K\S+' "$T/rower.log" || echo 0,0)"; C=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | sort | uniq -c | head -40
[ "$A$B$C" = 000 ] && echo "PASS" || { echo "FAIL (passenger=$A rower=$B stabler=$C)"; exit 1; }
