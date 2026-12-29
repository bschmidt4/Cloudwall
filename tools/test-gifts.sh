#!/bin/bash
# A lagged player eats strange fruits, then uses every power once that changes themselves, while another stands in front of them. At the same time a
# second pair does so in a world of its own with everything that happens to others.
# With PICTURES set to a folder, opens windows and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8231}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
world() {
  "$G" --headless --path game -- --server --map testland --tame --no-islands --weather clear --time 0.3 --start 0 --no-caves --shortcuts --world "$W/$1.db" --port $2 > "$T/$1.log" 2>&1 &
  dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $(($2+1)) --port $2 --latency 100 --loss 2 > /dev/null 2>&1 &
  ready "$T/$1.log"
}
world server $PORT
world server2 $((PORT+2))
play() { timeout 200 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $2 --sounds "$W/$1.wav" ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
play fruitwatcher $PORT & N=$!
play sufferer $((PORT+2)) & N2=$!
play doer $((PORT+3)) & B2=$!
play eater $((PORT+1)); B=$?
wait $N; A=$?
wait $B2; D=$?
wait $N2; C=$?
grep -hE 'RESULT|PROBLEM|corrected|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
heard "$T/eater.log" spell-fire spell-wind spell-pull spell-quake spell-stone spell-light spell-leap spell-water spell-heal spell-jump ward-rises ui-strong || B=2
[ "$A$B$C$D" = 0000 ] && echo "PASS: strange fruits teach what they should" || { echo "FAIL (fruitwatcher=$A eater=$B sufferer=$C doer=$D)"; exit 1; }
