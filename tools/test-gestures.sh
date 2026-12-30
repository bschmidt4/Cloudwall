#!/bin/bash
# One lagged player waves, bows, dances and so on. The other one stands before them, and checks that all of it is seen, that it ends, and that
# nobody's arms jump. With PICTURES set to a folder, takes some, and with FILMS, keeps all that the other one sees.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8571}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --no-islands --no-caves --weather clear --time 0.4 --start 0 --shortcuts --world "$W" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
[ -n "$FILMS" ] && mkdir -p "$FILMS"
play() { timeout 100 "$G" $([ -n "$PICTURES$FILMS" ] && echo "--position 2000,50 --resolution ${SIZE:-1280x720}" || echo --headless) --audio-driver Dummy --path game -- --autopilot --role "$1" --name "$1" --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} $([ "$1" = audience ] && echo "${FILMS:+--film $FILMS}") > "$T/$1.log" 2>&1; }
play audience & H=$!
play gesturer; A=$?
wait $H; B=$?
grep -hE '\[gesture\]|PROBLEM|ERROR:|Exception|^ +at Cloudwall' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use'
[ "$A$B" = 00 ] && echo "PASS" || { echo "FAIL (gesturer=$A audience=$B)"; exit 1; }
