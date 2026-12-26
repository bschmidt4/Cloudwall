#!/bin/bash
# A lagged player climbs, swims, catches the cliff edge and falls into the void. The server is then
# killed without warning and restarted, and the player must return to where they stood.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-7841}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --shortcuts --build-anywhere --world "$W" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; ready "$T/server$1.log"; }
play() { "$G" --headless --path game -- --autopilot --role "$1" --name Rover --port "$2" > "$T/$1.log" 2>&1; echo "$1 exit=$?"; }
serve 1
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > "$T/proxy.log" 2>&1 &
sleep 1
play roam $((PORT+1)) | tee "$T/exits"
kill -9 $SERVER; sleep 1
serve 2
play return $PORT | tee -a "$T/exits"
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/{roam,return}.log "$T"/server*.log | sort | uniq -c | head -40
[ "$(grep -c 'exit=0' "$T/exits")" = 2 ] && echo "PASS" || { echo "FAIL"; exit 1; }
