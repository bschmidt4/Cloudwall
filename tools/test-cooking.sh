#!/bin/bash
# One lagged player makes a fire on a mountain, fries meat in a pan and eats it, and leaves a pot with water and food on the
# fire. The server is killed and started again, and the same player finds the pot as it was, adds to it and serves it.
# With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-7991}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map testland --tame --start 1 --shortcuts --time 0.3 --world "$W/world.db" --port $PORT >> "$T/server.log" 2>&1 & S=$!; disown $S; }
play() { timeout 130 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role "$1" --name chef --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
serve; ready "$T/server.log"
play cook; A=$?
# Long enough to be saved
sleep 6; kill -9 $S; sleep 1
serve; ready "$T/server.log" 2
play diner; B=$?
kill $S 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-300 | head -20
[ "$A$B" = 00 ] && echo "PASS: food is thrown into pots and pans, cooks there, and is still there after a restart" || { echo "FAIL (cook=$A diner=$B)"; exit 1; }
