#!/bin/bash
# One lagged player lights rockets of all colors at night. The other one stands 75 m away and checks that all of them burst in the sky. With PICTURES set
# to a folder, takes some, and with FILMS, keeps all that the other one sees.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8576}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --no-islands --no-caves --weather clear --time ${TIME:-0.95} --start 0 --shortcuts --world "$W" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
[ -n "$FILMS" ] && mkdir -p "$FILMS"
play() { timeout 100 "$G" $([ -n "$PICTURES$FILMS" ] && echo "--position 2000,50 --resolution ${SIZE:-1280x720}" || echo --headless) --audio-driver Dummy --path game -- --autopilot --role "$1" --name "$1" --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} $([ "$1" = beholder ] && echo "${FILMS:+--film $FILMS}") > "$T/$1.log" 2>&1; }
play beholder & H=$!
play igniter; A=$?
wait $H; B=$?
grep -hE '\[rocket\]|PROBLEM|ERROR:|Exception|^ +at Cloudwall' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use'
[ "$A$B" = 00 ] && echo "PASS" || { echo "FAIL (igniter=$A beholder=$B)"; exit 1; }
