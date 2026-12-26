#!/bin/bash
# Someone falls asleep on an upper floor, the server is killed, and a thief finds, robs and kills the body. The server is
# killed again, and the owner wakes up in their bed and takes the house down under the thief, who sleeps there by then.
# With PICTURES set to a folder, opens windows and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8081}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --time 0.3 --start 0 --no-caves --shortcuts --world "$W" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; disown $SERVER; ready "$T/server$1.log"; }
play() { timeout 90 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role "$1" --name "$2" --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
serve 1; play dreamer ann; A=$?
sleep 3; kill -9 $SERVER; sleep 0.5
serve 2; play thief ben; B=$?
sleep 3; kill -9 $SERVER; sleep 0.5
serve 3; play waker ann; C=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|^ +at Cloudwall|\[server\] st' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use'
[ "$A$B$C" = 000 ] && echo "PASS: robbed and killed asleep, and woke up in bed" || { echo "FAIL (dreamer=$A thief=$B waker=$C)"; exit 1; }
