#!/bin/bash
# Little birds: first by themselves in all that they do, then in the world, where someone walks up to them. With PICTURES set to a folder, it is filmed.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8291}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
timeout 60 "$G" --headless --path game --fixed-fps 30 -- --flocks > "$T/alone.log" 2>&1 & ALONE=$!
"$G" --headless --path game -- --server --map mainland --start "${START:-0}" --tame --weather clear --time 0.35 --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 & SERVER=$!
ready "$T/server.log"
timeout 120 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role birder --name birder --port $PORT ${SECONDS_LONG:+--seconds $SECONDS_LONG} ${PICTURES:+--film "$PICTURES" --follow} > "$T/birder.log" 2>&1; A=$?
wait $ALONE; B=$?
grep -hE 'RESULT|PROBLEM|below the ground|times its speed from|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use|resources still' | cut -c1-400 | sort | uniq -c | head -30
[ "$A$B" = 00 ] && echo "PASS: little birds fly, come down and are afraid of people" || { echo "FAIL (world=$A alone=$B)"; exit 1; }
