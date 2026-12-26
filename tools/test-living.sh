#!/bin/bash
# Two lagged players on a server whose minutes are much shorter: one drinks and then dies of thirst, with the server
# killed in between, and the other freezes on a mountain. Both must see the same time of day.
# With PICTURES set, takes pictures of four places at seven times of the day instead.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-7961}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
mkdir "$T/data"; cp game/data/*.json "$T/data"
if [ -z "$PICTURES" ]; then
  for rule in food:4 water:0.5 starve:0.3 heal:0.1 expose:0.1 recover:0.05 exposed:0.2; do
    sed -i "s/\"${rule%:*}Minutes\": [0-9.]*/\"${rule%:*}Minutes\": ${rule#*:}/" "$T/data/rules.json"
  done
fi
serve() { "$G" --headless --path game -- --server --map testland --tame --start 1 --shortcuts --time 0.2 --data "$W/data" --world "$W/world.db" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; disown $SERVER; ready "$T/server$1.log"; }
play() { timeout 70 "$G" $([ -n "$PICTURES" ] || echo --headless) --path game -- --autopilot --role "$1" --name "$1" --port "$2" $3 ${PICTURES:+--pictures "$PICTURES"} > "$T/$1$3.log" 2>&1; }
serve 1
if [ -n "$PICTURES" ]; then
  play stargazer $PORT; A=$?; kill $SERVER; cat "$T/stargazer.log" | grep -E 'RESULT|PROBLEM|ERROR' | head -20; exit $A
fi
dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll proxy --listen $((PORT+1)) --port $PORT --latency 100 --loss 2 > /dev/null 2>&1 &
sleep 0.5
play climber $((PORT+1)) & C=$!
play drinker $((PORT+1)); A=$?
wait $C; C=$?
sleep 2.5
kill -9 $SERVER; sleep 0.5
serve 2
play drinker $PORT --again; B=$?
kill $SERVER 2>/dev/null
grep -hE 'RESULT|PROBLEM|ERROR:|Exception|disconnected' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | head -20
[ "$A$B$C" = 000 ] && grep -ho 'start=[0-9.]*' "$T"/{climber,drinker}.log | awk -F= '{t[NR]=$2} END {d=t[1]-t[2]; if (d<0) d=-d; exit !(NR==2 && d<0.001)}' \
  && echo "PASS: thirst and cold kill when they should, and everyone sees the same time" || { echo "FAIL (drinker=$A again=$B climber=$C)"; exit 1; }
