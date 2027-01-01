#!/bin/bash
# One player strikes another out of a run in every way there is, walks up to a horse that runs, and sneaks up to another one and to a wolf, which never see
# what hits them. About a minute. With FILM set to a folder, opens a window and keeps numbered pictures for a film.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8391}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --weather clear --start 0 --shortcuts --time 0.35 --no-caves --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
play() { timeout 110 "$G" $([ -n "$FILM" ] && [ $1 = sneaker ] && echo "--audio-driver Dummy --resolution 1280x720" || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $PORT --dress "$2" $([ $1 = sneaker ] && echo "${FILM:+--film $FILM}") > "$T/$1.log" 2>&1; }
play dummy "$DUMMY" &
play sneaker "$SNEAKER"; A=$?
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-500
[ "$A" = 0 ] && echo "PASS: strikes from a run land, and nobody notices whoever sneaks" || { echo "FAIL ($A)"; exit 1; }
