#!/bin/bash
# An admin, one of the names that the server was started with, watches someone unseen, goes there and back, tells everyone something and bans them,
# through the window and keys that people use. Before that the culprit reports them, and is given back what they lost. Then they can't come back, also after the server starts again. Tries flying about and the way to the edge as well.
# With PICTURES set to a folder, opens windows and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8541}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
BAD=0
serve() { "$G" --headless --path game -- --server --map testland --tame --no-islands --weather clear --time 0.3 --start 0 --shortcuts --admins "warden, nobody" --world "$W/world.db" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; disown $SERVER; ready "$T/server$1.log"; }
play() { timeout 130 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot $2 --name $1 --key "$W/$1.key" --port $PORT ${PICTURES:+--pictures "$PICTURES"} > "$T/$1$3.log" 2>&1; }
says() { grep -q "$2" "$T/$1.log" && echo "$1: as it should" || { echo "PROBLEM: $1 doesn't say \"$2\""; tail -n 5 "$T/$1.log"; BAD=1; }; }
serve 1
says server1 "warden"
# Nobody is remembered who was there for less than ten seconds.
play warden "--seconds 14" -first
# The world is saved every few seconds.
sleep 6; kill -9 $SERVER; sleep 0.5
serve 2
play culprit "--role culprit" & N=$!
play warden "--role warden"; A=$?
wait $N
says culprit "disconnected: You are banned"
says culprit "has its stones back"
says server2 "culprit reported warden (insults): Follows me around"
says server2 "banned culprit"
sleep 6; kill -9 $SERVER; sleep 0.5
serve 3; play culprit "--seconds 3" -later; says culprit-later "You are banned"
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|^ +at Cloudwall' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
[ $A$BAD = 00 ] && echo "PASS: admins keep order" || { echo "FAIL (warden=$A)"; exit 1; }
