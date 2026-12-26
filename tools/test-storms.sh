#!/bin/bash
# On the full mainland, a lagged player goes through the strong weather of five regions: lightning, poison fog, a sandstorm, a blizzard and an eruption.
# With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8241}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map mainland --tame --weather clear --time 0.3 --start 0 --shortcuts --world "$W" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > "$T/proxy.log" 2>&1 &
sleep 1
"$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role stormy --name Gale --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/stormy.log" 2>&1; A=$?
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T/stormy.log" "$T/server.log" | sort | uniq -c | head -40
[ $A = 0 ] && echo "PASS" || { echo "FAIL"; exit 1; }
