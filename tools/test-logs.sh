#!/bin/bash
# Two players, one of them lagged, drop, strike, climb over and dig under loose logs.
# Both must end up seeing every log in exactly the same place.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-7851}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --weather clear --start 0 --shortcuts --build-anywhere --world "$W" --port $PORT > "$T/server.log" 2>&1 & ready "$T/server.log"
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > "$T/proxy.log" 2>&1 & sleep 1
play() { "$G" --headless --path game -- --autopilot --role "$1" --name "$1" --port "$2" > "$T/$1.log" 2>&1; }
play watcher $PORT & A=$!
play feller $((PORT+1)); B=$?
wait $A; A=$?
grep -hE 'RESULT|slip\]|still moving|ERROR|Exception|disconnected' "$T"/*.log
[ $A = 0 ] && [ $B = 0 ] && [ "$(grep -ho 'layout=[0-9a-f]*' "$T"/*.log | sort -u | wc -l)" = 1 ] \
  && echo "PASS: both saw the same logs" || { echo "FAIL (watcher=$A feller=$B)"; exit 1; }
