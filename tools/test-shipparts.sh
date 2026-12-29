#!/bin/bash
# A lagged player puts a found wheel and sail on a ship, hangs up eight figureheads one after another and wakes each, while another watches from a ship
# ahead of it. In a world of its own, a third takes what is still good off a wreck on an island.
# With PICTURES set to a folder, opens windows and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8291}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
world() {
  "$G" --headless --path game -- --server --map testland --tame --weather clear --time 0.3 --start 0 --no-caves --shortcuts --world "$W/$1.db" --port $2 "${@:3}" > "$T/$1.log" 2>&1 &
  dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $(($2+1)) --port $2 --latency 100 --loss 2 > /dev/null 2>&1 &
}
world ships $PORT --no-islands --figures
world sky $((PORT+2)) --wrecks
ready "$T/ships.log"
ready "$T/sky.log"
play() { timeout 170 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $2 --sounds "$W/$1.wav" ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
play figured $PORT & N=$!
play wrecker $((PORT+3)) & H=$!
play figurer $((PORT+1)); A=$?
wait $N; B=$?
wait $H; C=$?
grep -hE '\[figure\]|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
heard "$T/figured.log" spell-wind ward-rises bear-warns thunder spell-heal || B=2
[ "$A$B$C" = 000 ] && echo "PASS: figureheads wake, and parts come off wrecks and go onto ships" || { echo "FAIL (figurer=$A figured=$B wrecker=$C)"; exit 1; }
