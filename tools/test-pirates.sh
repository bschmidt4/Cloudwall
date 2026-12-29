#!/bin/bash
# With PICTURES set to a folder, opens a window and takes pictures as well.
# Someone with 100 ms of lag is on a ship full of loot beyond the cliffs. Sky pirates come and shoot at it, and are boarded and beaten. Then there is
# loot in their chest, and their ship can be flown. The crew is weak here, and loads fast: this is not about who fights better. Someone else visits a hideout on another server.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8411}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
mkdir "$T/data"; cp game/data/*.json "$T/data"
sed -i 's/"loadSeconds": 7, "miss": 4, "strength": 1.3/"loadSeconds": 5, "miss": 1, "strength": 1/; s/"crew": { "bandits": 3, "archers": 2, "chiefs": 1 }/"crew": { "bandits": 2, "archers": 1 }/; s/"attack": { "damage": 16,/"attack": { "damage": 8,/; s/"attack": { "damage": 14,/"attack": { "damage": 7,/' "$T/data/rules.json"
"$G" --headless --path game -- --server --map testland --no-islands --weather clear --time 0.3 --start 0 --no-caves --shortcuts --pirates --data "$W/data" --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 &
"$G" --headless --path game -- --server --map testland --island-seed 4 --weather clear --time 0.3 --start 0 --no-caves --shortcuts --world "$W/islands.db" --port $((PORT+2)) > "$T/islands.log" 2>&1 &
ready "$T/server.log" && ready "$T/islands.log" || exit 1
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
play() { timeout 115 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $2 ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
play lodger $((PORT+2)) & N=$!
play smuggler $((PORT+1)); R=$?
wait $N; L=$?
[ -n "$KEEP" ] && cp "$T"/*.log "$KEEP"
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-500
[ "$R$L" = 00 ] && echo "PASS: sky pirates hunt, shoot, can be beaten, and have hideouts" || { echo "FAIL (smuggler=$R lodger=$L)"; exit 1; }
