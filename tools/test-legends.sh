#!/bin/bash
# A lagged player raises a hill under a house and then a wall, while another rides up at that house. In a world of its own, a third holds a cloud
# island in its place.
# With PICTURES set to a folder, opens windows and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8271}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
world() {
  "$G" --headless --path game -- --server --map testland --tame --weather clear --time 0.3 --start 0 --no-caves --shortcuts --world "$W/$1.db" --port $2 "${@:3}" > "$T/$1.log" 2>&1 &
  dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $(($2+1)) --port $2 --latency 100 --loss 2 > /dev/null 2>&1 &
}
world land $PORT --no-islands --pieces 1
world sky $((PORT+2)) --themes Vault
ready "$T/land.log"
ready "$T/sky.log"
play() { timeout 150 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $2 --sounds "$W/$1.wav" ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
play rider $((PORT+1)) & N=$!
play holder $((PORT+3)) & H=$!
play raiser $((PORT+1)); A=$?
wait $N; B=$?
wait $H; C=$?
grep -h "\[server\] players" "$T"/land.log | sed "s/.*tick p50/tick p50/" | cut -d" " -f2-5 | sort -t= -k4 -n | tail -2
grep -hE '\[legend\]|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
heard "$T/rider.log" spell-quake rock-breaks || B=2
heard "$T/holder.log" ward-rises || C=2
[ "$A$B$C" = 000 ] && echo "PASS: the land rises with all that is on it, and an island stands still" || { echo "FAIL (raiser=$A rider=$B holder=$C)"; exit 1; }
