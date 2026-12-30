#!/bin/bash
# Three players attack one from all sides. Once that one parries somebody, the others can't hurt them for a moment.
# With FILM set to a folder, opens a window and keeps numbered pictures for a film.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8381}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --weather clear --start 0 --shortcuts --time 0.35 --no-caves --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
play() { timeout 110 "$G" $([ -n "$FILM" ] && [ $1 = 0 ] && echo "--audio-driver Dummy --resolution 1280x720" || echo --headless) --path game -- --autopilot --role brawler$1 --name brawler$1 --port $PORT ${FILM:+--film "$FILM"} > "$T/$1.log" 2>&1; }
for i in 1 2 3; do play $i & done
play 0; A=$?
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-500
[ "$A" = 0 ] && echo "PASS: a parry keeps everyone away" || { echo "FAIL ($A)"; exit 1; }
