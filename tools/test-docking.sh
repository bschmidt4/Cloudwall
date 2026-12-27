#!/bin/bash
# Someone with 100 ms of lag and 2% packet loss flies a ship against an island, which must stop it, ties it up there, drifts along with the island, and flies off again.
# With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8406}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
world=(--server --map testland --tame --weather clear --time 0.3 --start 0 --no-caves --island-seed ${SEED:-4})
"$G" --headless --path game -- "${world[@]}" --shortcuts --ship-by-island --world "$W" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log" || exit 1
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency ${LATENCY:-100} --loss 2 > /dev/null 2>&1 &
BAD=0
timeout 110 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role docker --name docker --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/docker.log" 2>&1 || BAD=1
grep -hE '\[(docker|hurt)\]|PROBLEM|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
grep -q RESULT "$T/docker.log" || { echo "never finished:"; tail -n 5 "$T/docker.log"; }
[ -n "$PICTURES" ] || grep -qE 'corrections=[0-8] largest=0\.0[0-5][0-9]' "$T/docker.log" || BAD=rough
[ $BAD = 0 ] && echo "PASS: an island stops a ship, and carries it along once it is tied up" || { echo "FAIL ($BAD)"; exit 1; }
