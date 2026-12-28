#!/bin/bash
# A lagged player jumps off a cliff, glides to an island that drifts by, rides its wind up and glides home. The server is then
# killed and restarted, and the islands must go on where they were, for another trip.
# With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8101}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --time 0.3 --start 0 --no-caves --shortcuts ${SEED:+--island-seed $SEED} --world "$W" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; disown $SERVER; ready "$T/server$1.log"; }
play() { timeout 180 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role sailor --name "$1" --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
serve 1; play ann; A=$?
sleep 3; kill -9 $SERVER; sleep 0.5
serve 2; play ben; B=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|\[glide\]|ERROR:|Exception|^ +at Cloudwall|\[server\] st' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use'
# At least 4 of the 6 are still there, and none is further along than it can have drifted meanwhile, at 3 m/s at most.
awk '!/^\[island\]/ {next} FNR == NR || FILENAME == ARGV[1] {x[$2 " " $3] = $4; z[$2 " " $3] = $5; then = $6; next}
  ($2 " " $3) in x {n++; if (($4 - x[$2 " " $3]) ^ 2 + ($5 - z[$2 " " $3]) ^ 2 > (3 * ($6 - then) + 10) ^ 2) far = 1; took = $6 - then} END {print "islands still there:", n + 0, "after", took, "s"; exit n < 4 || far}' "$T/ann.log" "$T/ben.log" || B=islands
[ "$A$B" = 00 ] && echo "PASS: glided to an island and home again, also after a restart" || { echo "FAIL (ann=$A ben=$B)"; exit 1; }
