#!/bin/bash
# Someone with a lagged connection lays a keel with the mouse, builds a small ship on it and goes aboard. A stranger robs its chest but can take
# nothing apart. The server is killed and restarted, and the ship must be there exactly as it was. PICTURES: a folder for pictures.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8401}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --time 0.4 --start 0 --no-caves --no-islands --shortcuts --world "$W" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; disown $SERVER; ready "$T/server$1.log"; }
play() { timeout 170 "$G" $([ -n "$PICTURES" ] && [ "$1" = shipwright ] || echo --headless) --path game -- --autopilot --role "$1" --name "$1" --port "$2" ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
serve 1
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
sleep 0.5
play stowaway $PORT & H=$!
play shipwright $((PORT+1)); A=$?
wait $H; B=$?
kill -9 $SERVER; sleep 0.5
serve 2
play salvager $PORT; C=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|^ +at Cloudwall|\[server\] st' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use'
[ "$A$B$C" = 000 ] && [ "$(grep -ho 'ship=[0-9a-f]*' "$T"/{shipwright,stowaway,salvager}.log | sort -u | wc -l)" = 1 ] \
  && echo "PASS: a ship can be built, robbed and found again" || { echo "FAIL (shipwright=$A stowaway=$B salvager=$C)"; exit 1; }
