#!/bin/bash
# A lagged player takes in essences, wears a relic, and must run, jump and carry as much better as the rules say. The server is then
# killed, and they must be just as strong afterwards, with the same things, and still be after they fell into the void.
# With PICTURES set to a folder, opens windows and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8141}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --time 0.3 --start 0 --no-caves --shortcuts --world "$W" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; disown $SERVER; ready "$T/server$1.log"; }
play() { timeout 100 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role "$1" --name ann --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
serve 1; play blessed; A=$?
sleep 5; kill -9 $SERVER; sleep 0.5
serve 2; play reborn; B=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|corrected|PROBLEM|ERROR:|Exception|^ +at Cloudwall' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use'
C=0; diff <(grep '^\[same\]' "$T/blessed.log") <(grep '^\[same\]' "$T/reborn.log") && grep -q '^\[same\]' "$T/blessed.log" || C=different
[ "$A$B$C" = 000 ] && echo "PASS: relics and powers last, through restarts and death" || { echo "FAIL (blessed=$A reborn=$B same=$C)"; exit 1; }
