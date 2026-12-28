#!/bin/bash
# Two lagged players on a cloud island that drifts: one walks into its trees and walls, picks a plant, empties a chest, makes a fire
# and leaves a bag there. The other must see all of it in the same places, and so must someone who comes after the server was killed.
# With PICTURES set to a folder, opens windows and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8121}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --time 0.3 --start 0 --no-caves --shortcuts --themes Vault --world "$W" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; disown $SERVER; ready "$T/server$1.log"; }
play() { timeout 120 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
serve 1
play islander & N=$!
play settler; A=$?
wait $N; B=$?
# The world is saved every few seconds.
sleep 7; kill -9 $SERVER; sleep 0.5
serve 2; play castaway; C=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
same() { grep '^\[same\]' "$T/$1.log" | sort; }
for who in islander castaway; do diff <(same settler) <(same $who) || C=different; done
[ "$(same settler | wc -l)" -ge 3 ] || C=little
[ "$A$B$C" = 000 ] && echo "PASS: what people do on an island drifts along with it, and is still there after a restart" || { echo "FAIL (settler=$A islander=$B castaway=$C)"; exit 1; }
