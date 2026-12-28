#!/bin/bash
# With PICTURES set to a folder, opens windows and takes pictures as well.
# Two ships in the air. Someone with 100 ms of lag shoots a harpoon through a balloon of the other one, and one with a rope into its wall. Whoever
# is on that sees it from inside, is pulled beside the first ship, cuts the rope, hangs from the last bolt, and pulls that out. At the same time, on
# a second server, someone is pulled all the way over from a ship far away and hangs over nothing.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8421}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
mkdir "$T/data"; cp game/data/*.json "$T/data"
serve() {
  "$G" --headless --path game -- --server --map testland --tame --no-islands --weather clear --time 0.3 --start 0 --no-caves --shortcuts --harpoon --data "$W/data" --world "$W/world$1.db" --port $1 > "$T/server$1.log" 2>&1 &
  dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $(($1+1)) --port $1 --latency 100 --loss 2 > /dev/null 2>&1 &
}
play() { timeout 115 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $2 ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
serve $PORT; serve $((PORT+2))
ready "$T/server$PORT.log" && ready "$T/server$((PORT+2)).log" || exit 1
play harpooned $PORT & A=$!
play harpooner $((PORT+1)) & B=$!
play far-harpooned $((PORT+3)) & C=$!
play far-harpooner $((PORT+2)) & D=$!
wait $A; A=$?; wait $B; B=$?; wait $C; C=$?; wait $D; D=$?
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-500
[ "$A$B$C$D" = 0000 ] && echo "PASS: ballistas pull ships and people over" || { echo "FAIL (harpooned=$A harpooner=$B far-harpooned=$C far-harpooner=$D)"; exit 1; }
