#!/bin/bash
# A world that is full has the next one wait in line, who gets in once someone leaves. Then its file is destroyed, and the world comes back from a copy
# with that player where they were. COUNT changes how many fill it.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8581}"; COUNT="${COUNT:-20}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
BAD=0
start() { "$G" --headless --path game -- --server --map testland --tame --no-islands --no-caves --weather clear --start 0 --max-players $COUNT --world "$W/world.db" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; disown $SERVER; ready "$T/server$1.log"; }
says() { grep -q "$2" "$T/$1.log" && echo "$1: as it should" || { echo "PROBLEM: $1 doesn't say \"$2\""; tail -n 5 "$T/$1.log"; BAD=1; }; }
play() { timeout 100 "$G" --headless --path game -- --autopilot --seconds $2 --name Late --key "$W/late.key" --port $PORT > "$T/$1.log" 2>&1; }
start 1
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll --count $COUNT --seconds 12 --port $PORT > "$T/bots.log" 2>&1 & B=$!
# All of them are in once the first line about them says so.
for i in $(seq 60); do grep -q "connected=$COUNT/$COUNT" "$T/bots.log" && break; sleep 0.5; done
play late 14
wait $B
says bots "joined=$COUNT/$COUNT lost=0"
says late "number 1 of 1 in line"
says late "RESULT"
sleep 5; kill -9 $SERVER; sleep 0.5
# A copy is made at the start as well, of what was there until now, unless there is one from minutes ago. So the first one has to look older.
for f in "$T"/world-backups/*.db; do mv "$f" "$T/world-backups/2026-01-01_00-00-00.db"; done
start 2; says server2 "copied the world to"; kill -9 $SERVER; sleep 0.5
rm -f "$T/world.db-wal" "$T/world.db-shm"; head -c 5000 /dev/urandom > "$T/world.db"
"$G" --headless --path game -- --server --world "$W/world.db" --port $PORT > "$T/broken.log" 2>&1; says broken "could not start"
"$G" --headless --path game -- --server --world "$W/world.db" --go-back latest > "$T/back.log" 2>&1; says back "the world is as it was at"
start 3; play later 4
says later "RESULT"
says server3 "saved to"
# The name still belongs to that key, so the world remembers who was there.
timeout 60 "$G" --headless --path game -- --autopilot --seconds 3 --name Late --key "$W/thief.key" --port $PORT > "$T/thief.log" 2>&1; says thief "belongs to another computer"
kill -9 $SERVER; sleep 0.5
[ $BAD = 0 ] && echo "PASS: whoever waits gets in, and a destroyed world comes back" || { echo "FAIL"; exit 1; }
