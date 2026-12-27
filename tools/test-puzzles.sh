#!/bin/bash
# Two lagged players: one solves the puzzles of up to five islands with only what a player can see, walks into a vault and empties its
# chest. The other must see every stone as it is. The server is then killed and restarted, and the vaults must still be open.
# KINDS says which puzzles there are. Where voices help, the other one stands on the plate, and says through a file which rune comes next.
# With PICTURES set to a folder, opens windows and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8131}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
export KINDS="${KINDS:-Glow,Order,Wind}" VOICE=$(dirname "$W")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --time 0.3 --start 0 --no-caves --shortcuts --island-seed ${SEED:-4} --puzzles $KINDS --world "$W" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; disown $SERVER; ready "$T/server$1.log"; }
play() { timeout 260 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/$1.log" 2>&1; }
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
serve 1
play guesser & N=$!
play solver; A=$?
wait $N; B=$?
# The world is saved every few seconds.
sleep 5; kill -9 $SERVER; sleep 0.5
serve 2; play late; C=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-600
same() { grep '^\[same\]' "$T/$1.log" | sort; }
for who in guesser late; do diff <(same solver) <(same $who) || C=different; done
[ "$(same solver | wc -l)" -ge 3 ] || C=little
[ "$A$B$C" = 000 ] && echo "PASS: puzzles open vaults, for everyone, and for good" || { echo "FAIL (solver=$A guesser=$B late=$C)"; exit 1; }
