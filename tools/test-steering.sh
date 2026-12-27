#!/bin/bash
# Someone with 100 ms of lag and 2% packet loss takes the helm of a ship, flies it ahead, round curves, up and down, and stops it, while someone else
# walks up and down on deck and is refused the helm. Neither may fall off or be corrected by more than a few centimeters.
# With PICTURES set to a folder, opens a window for the captain and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8396}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --weather clear --time 0.3 --start 0 --no-caves --no-islands --shortcuts --idle-ships 1 --world "$W" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log" || exit 1
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency ${LATENCY:-100} --loss 2 > /dev/null 2>&1 &
P=()
for role in captain sailmate; do
  windowed=; [ -n "$PICTURES" ] && [ $role = captain ] && windowed=1
  timeout 110 "$G" $([ -n "$windowed" ] || echo --headless) --path game -- --autopilot --role $role --name $role --port $((PORT+1)) ${windowed:+--pictures "$PICTURES"} > "$T/$role.log" 2>&1 & P+=($!)
done
BAD=0
for p in "${P[@]}"; do wait $p || BAD=1; done
grep -hE '\[(captain|sailmate)\]|PROBLEM|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
for role in captain sailmate; do grep -q RESULT "$T/$role.log" || { echo "$role never finished:"; tail -n 5 "$T/$role.log"; BAD=1; }; done
smooth() { [ "$(cat "$T"/{captain,sailmate}.log | grep -cE 'corrections=[0-8] largest=0\.0[0-5][0-9]')" = 2 ]; }
[ -n "$PICTURES" ] || smooth || BAD=rough
[ $BAD = 0 ] && echo "PASS: people steer a ship while others walk about on it" || { echo "FAIL ($BAD)"; exit 1; }
