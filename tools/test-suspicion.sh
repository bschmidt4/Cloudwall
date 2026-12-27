#!/bin/bash
# A crowd of bots with an aim like that of people fights with bows, spears and swords. Three archers among them never miss their aim.
# The server has to suspect at least one of those, as some die too often to aim for long, and nobody else. It does nothing to them.
# COUNT, PERFECT and SECONDS_ change how many there are, how many of them cheat, and how long they fight.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8561}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map testland --tame --no-islands --no-caves --weather clear --time 0.3 --start 0 --shortcuts --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 &
ready "$T/server.log"
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll --count ${COUNT:-50} --seconds ${SECONDS_:-50} --scenario battle --perfect ${PERFECT:-3} --port $PORT > "$T/bots.log" 2>&1
grep -h 'PROBLEM\|FIGHT\|RESULT\|reason' "$T/bots.log"
grep -h '^\[report\]\|ERROR:\|Exception' "$T/server.log" | grep -vE 'BUG: Unref|RID alloc|Pages in use' | cut -c1-300 | sort | uniq -c
WHO=$(grep -oE "^\[report\] Bot(1|4|7) looks suspicious. Follows" "$T/server.log" | grep -oE "Bot[0-9]+" | sort -u | tr "\n" " ")
OTHERS=$(grep '^\[report\]' "$T/server.log" | grep -vcE 'Bot(1|4|7) looks')
[ -n "$WHO" ] && [ $OTHERS = 0 ] && ! grep -q 'PROBLEM' "$T/bots.log" && echo "PASS: only those who aim too well are suspected" || { echo "FAIL (suspected: $WHO, others: $OTHERS)"; exit 1; }
