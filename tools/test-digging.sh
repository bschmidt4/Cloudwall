#!/bin/bash
# Two lagged players build a cellar and dig together. The server is then killed without warning
# and restarted, and the ground must match what they saw.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-7831}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --start 0 --shortcuts --build-anywhere --world "$W" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; ready "$T/server$1.log"; }
play() { "$G" --headless --path game -- --autopilot --role "$1" --name "$1" --port "$2" > "$T/$1.log" 2>&1; echo "$1 exit=$?"; }
serve 1
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > "$T/proxy.log" 2>&1 &
sleep 1
play helper $((PORT+1)) & H=$!
play builder $((PORT+1))
wait $H
kill -9 $SERVER; sleep 1
serve 2
play check $PORT
grep -hE 'RESULT|ERROR:|Exception' "$T"/{builder,helper,check}.log "$T"/server*.log
[ "$(grep -ho 'ground=[0-9a-f]*' "$T"/{builder,helper,check}.log | sort -u | wc -l)" = 1 ] && echo "PASS: all copies match" || { echo "FAIL: ground differs"; exit 1; }
