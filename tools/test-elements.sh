#!/bin/bash
# "diver" lets the camera go under water. "spark" waits in a storm until lightning sets the ground on fire, and rises on the hot air above it and above a
# campfire. "wings" flies every kind of glider above a campfire. All at once, each in its own world. With FILM or PICTURES set to a folder, opens windows and keeps films or pictures in folders with their names.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8421}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
play() {
	# ONLY=wings plays just that one.
	[ -n "$ONLY" ] && [ "$ONLY" != $1 ] && { echo 0 > "$T/$1.end"; return; }
	local film= pictures= port=$((PORT + $3))
	[ -n "$FILM" ] && mkdir -p "$FILM/$1" && film="--film $FILM/$1"
	[ -n "$PICTURES" ] && mkdir -p "$PICTURES/$1" && pictures="--pictures $PICTURES/$1"
	"$G" --headless --path game -- --server --map testland --tame --weather $2 --start 0 --shortcuts --time 0.3 --no-caves --world "$W/$1.db" --port $port > "$T/$1-server.log" 2>&1 &
	local server=$!
	ready "$T/$1-server.log"
	timeout 130 "$G" $([ -n "$film$pictures" ] && echo "--audio-driver Dummy --resolution 1280x720" || echo --headless) --path game -- --autopilot --role $1 --name $1 --port $port $film $pictures > "$T/$1.log" 2>&1
	echo $? > "$T/$1.end"
	kill $server; wait $server 2>/dev/null
}
play diver clear 0 & A=$!
play spark storm 1 & B=$!
play wings clear 2 & C=$!
wait $A $B $C
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|^ +at Cloudwall|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-400
[ "$(cat "$T/diver.end")$(cat "$T/spark.end")$(cat "$T/wings.end")" = 000 ] && echo "PASS: ${ONLY:-under water, lightning, rising air and every glider}" || { echo FAIL; exit 1; }
