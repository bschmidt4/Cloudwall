#!/bin/bash
# One lagged player hums from one place after another, whispers, shouts, and goes down into a cellar. The other measures what comes out of
# their own speakers: it must fade with distance, come from the right side, be muffled and echo from below, and stop once they mute it.
# With PICTURES set to a folder, opens windows as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8151}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --no-islands --no-caves --weather clear --time 0.3 --start 0 --shortcuts --build-anywhere --world "$W" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
play() { timeout 110 "$G" $([ -n "$PICTURES" ] || echo --headless) --audio-driver Dummy --path game -- --autopilot --role "$1" --name "$1" --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
play hearer & H=$!
play caller; A=$?
wait $H; B=$?
grep -hE '\[voice\]|ERROR:|Exception|^ +at Cloudwall' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use'
[ "$A$B" = 00 ] && echo "PASS: voices are heard as they should be" || { echo "FAIL (caller=$A hearer=$B)"; exit 1; }
