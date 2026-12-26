#!/bin/bash
# First, one lagged player drops things, picks them up again, and watches logs and items float. Meanwhile
# 20 players on another server trade without pause while it is killed over and over at random moments.
# After every kill, the saved world must hold every item exactly once.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-7871}"; ROUNDS="${2:-6}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
B="dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll"
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
serve() { "$G" --headless --path game -- --server --map testland --tame --weather clear --start 0 --shortcuts --world "$W/$1.db" --port $2 >> "$T/$1.log" 2>&1 & }

serve porter $((PORT+1))
$B proxy --listen $((PORT+2)) --port $((PORT+1)) --latency 100 --loss 2 > /dev/null 2>&1 &
(ready "$T/porter.log"; timeout 70 "$G" --headless --path game -- --autopilot --role porter --name porter --port $((PORT+2)) > "$T/play.log" 2>&1; echo $? > "$T/porter.exit") & PORTER=$!
# Another watches logs drift down a river for most of a minute.
(ready "$T/porter.log"; timeout 80 "$G" --headless --path game -- --autopilot --role rafter --name rafter --port $((PORT+1)) > "$T/raft.log" 2>&1; echo $? > "$T/rafter.exit") & RAFTER=$!

FAILED=0
for ((i = 1; i <= ROUNDS; i++)); do
  serve trade $PORT; S=$!; disown $S
  ready "$T/trade.log" $i
  $B trade --port $PORT --give $((i == 1)) --seed $i --seconds 40 > "$T/bots$i.txt" 2>&1 & T1=$!
  # Killed before anyone has anything, the first round would leave nothing to count in all the others.
  if [ $i = 1 ]; then
    for ((n = 0; n < 150; n++)); do grep -q "everyone has" "$T/bots1.txt" && break; kill -0 $T1 2>/dev/null || break; sleep 0.2; done
    grep -q "everyone has" "$T/bots1.txt" || { echo "PROBLEM: the traders never got their goods, so nothing was tested:"; cat "$T/bots1.txt"; FAILED=1; }
  fi
  # Long enough for the first save, then any moment at all.
  sleep $((4 + RANDOM % 4)).$((RANDOM % 1000))
  kill -9 $S; kill $T1 2>/dev/null; wait $T1 2>/dev/null
  sleep 0.5
  $B count --world "$W/trade.db" || FAILED=1
done
wait $PORTER $RAFTER
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc' | sort | uniq -c
[ $FAILED = 0 ] && [ "$(cat "$T/porter.exit")" = 0 ] && [ "$(cat "$T/rafter.exit")" = 0 ] && echo PASS || { echo FAIL; exit 1; }
