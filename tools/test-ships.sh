#!/bin/bash
# A ship that flies in curves, climbs, stops and turns on the spot, with four lagged players walking, jumping and climbing all over it. Nobody may
# fall off or be corrected by more than a few centimeters, and in the end everyone must see everyone else in the same places on deck.
# Before that, without a network: people who stand on it for an hour must not creep, and nobody may get through the deck.
# With PICTURES set to a folder, opens windows and takes pictures as well. LATENCY changes the lag, in milliseconds there and back.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8391}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
timeout 120 "$G" --headless --path game -- --server --map flat --port $((PORT+2)) --ship-trial > "$T/trial.log" 2>&1 & A=$!
"$G" --headless --path game -- --server --map testland --tame --weather clear --time 0.3 --start 0 --no-caves --no-islands --shortcuts --test-ships 2 --world "$W" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency ${LATENCY:-100} --loss 2 > /dev/null 2>&1 &
P=()
for n in 0 1 2 3; do
  timeout 130 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role deckhand --name deck$n --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/deck$n.log" 2>&1 & P+=($!)
done
BAD=0
for p in $A "${P[@]}"; do wait $p || BAD=1; done
grep -hE '\[deck\]|\[ship\] (RESULT|THROUGH)|PROBLEM|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
for n in 0 1 2 3; do grep -q RESULT "$T/deck$n.log" || { echo "deck$n never finished:"; grep -aE "Fatal|Exception|ERROR" "$T/deck$n.log" | head -5; tail -n 5 "$T/deck$n.log"; }; done
# Everyone else must be seen where they say they stand.
cat "$T"/deck?.log | awk '$1=="[stands]" {x[$2]=$3; y[$2]=$4; z[$2]=$5; n++} $1=="[sees]" {s[++m]=$2" "$3" "$4" "$5}
  END {for (i=1;i<=m;i++) {split(s[i],a," "); d=sqrt((a[2]-x[a[1]])^2+(a[3]-y[a[1]])^2+(a[4]-z[a[1]])^2); if (d>w) w=d} printf "seen at most %.3f m from where they stand, %d of 12\n", w, m; exit !(n==4 && m==12 && w<0.03)}' || BAD=1
# The first number may be a little larger than on an island, because a ship is faster and turns. On an idle computer none is over 3 cm, but one that is
# busy with other checks plays some inputs a tick late, and those add up.
smooth() { [ "$(cat "$T"/deck?.log | grep -cE 'corrections=[0-8] largest=0\.0[0-5][0-9]')" = 4 ]; }
# With windows open or a very slow connection there are more of them.
[ -n "$PICTURES" ] || [ "${LATENCY:-100}" -gt 200 ] || smooth || BAD=rough
[ $BAD = 0 ] && echo "PASS: people walk about on a ship that turns and climbs as if it stood still" || { echo "FAIL ($BAD)"; exit 1; }
