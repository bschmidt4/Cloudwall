#!/bin/bash
# On the full mainland, a lagged player clears a small camp and opens its chest, is ambushed, opens a fallen star, and sees a huge animal and
# robbers. With PICTURES set to a folder, it takes some.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8271}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
# Not tame, as nobody would live in the camps then.
"$G" --headless --path game -- --server --map mainland --weather clear --time 0.4 --start 0 --shortcuts --world "$W" --port $PORT > "$T/server.log" 2>&1 & disown $!
SERVER=$!; ready "$T/server.log"
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 50 --loss 1 > /dev/null 2>&1 &
sleep 0.5
timeout 400 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role avenger --name mona --port $((PORT+1)) ${PICTURES:+--pictures "$PICTURES"} > "$T/avenger.log" 2>&1; A=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | sort | uniq -c | head -40
[ "$A" = 0 ] && echo "PASS" || { echo "FAIL (avenger=$A)"; exit 1; }
