#!/bin/bash
# A lagged player rolls dice, flips a coin, winds up a music box, breaks a jar and draws a card, while another watches.
# With PICTURES set to a folder, opens windows and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8251}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --no-islands --weather clear --time 0.3 --start 0 --no-caves --shortcuts --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 & SERVER=$!
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
ready "$T/server.log"
play() { timeout 200 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $2 --sounds "$W/$1.wav" ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
play punter $PORT & N=$!
play gambler $((PORT+1)); B=$?
wait $N; A=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|\[luck\]|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
heard "$T/gambler.log" page ui-no put-down pot-drop || B=2
heard "$T/punter.log" page put-down pot-drop || A=2
[ "$A$B" = 00 ] && echo "PASS: luck falls as it should" || { echo "FAIL (punter=$A gambler=$B)"; exit 1; }
