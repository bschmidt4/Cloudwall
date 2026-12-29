#!/bin/bash
# On the full mainland, players deal with traders on the road only by what the screen says: with one who has an animal and puts up a stand, and with one
# who is alone and lays out a rug. A third watches how they settle for the night. Two more do the same on islands, at a stall and with
# someone who holds out what they have. With PICTURES set to a folder, it takes some, and with FILMS,
# it keeps all that is on the screen there. PARTS can be some of stand, solo, rich, night, stall and hands.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8871}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
part() {
  local sort=$1 port=$2 time=0.4 role=customer
  [ "$sort" = night ] && { time=0.77; role=nightowl; }
  local where="--map mainland"
  case $sort in
    stall) role=stallgoer; where="--map testland --no-caves --themes Village,City,Bazaar" ;;
    hands) role=stroller; where="--map testland --no-caves --themes Garden,Monastery,Academy,Shrine,Theatre,Camp" ;;
  esac
  "$G" --headless --path game -- --server $where --tame --weather clear --time $time --start 0 --shortcuts $(case $sort in stall|hands) ;; *) echo --traders ${sort/night/stand} ;; esac) --world "$W/$sort.db" --port $port > "$T/$sort-server.log" 2>&1 & local server=$!
  ready "$T/$sort-server.log"
  [ -n "$FILMS" ] && mkdir -p "$FILMS/$sort"
  timeout ${LONGEST:-330} "$G" $([ -n "$PICTURES$FILMS" ] && echo "--audio-driver Dummy --position 2000,50 --resolution ${SIZE:-1280x720}" || echo --headless) --path game -- --autopilot --role $role --name "$sort" --key "$W/$sort.key" --port $port \
    ${PICTURES:+--pictures "$PICTURES"} ${FILMS:+--film "$FILMS/$sort"} > "$T/$sort.log" 2>&1
  echo $? > "$T/$sort.code"
  kill $server 2>/dev/null
}
I=0
for sort in ${PARTS:-stand solo night stall hands}; do part $sort $((PORT + I)) & P="$P $!"; I=$((I + 1)); done; wait $P
grep -hE 'RESULT|PROBLEM|hands off|fastest|ERROR:|Exception|disconnected|^ +at Cloudwall' "$T"/*.log | grep -vE 'BUG: Unref|RID alloc|Pages in use' | sort | uniq -c | head -40
BAD=0
for sort in ${PARTS:-stand solo night stall hands}; do [ "$(cat "$T/$sort.code")" = 0 ] || { BAD=1; echo "PROBLEM: $sort"; tail -n 5 "$T/$sort.log"; }; done
# Whatever else went well, nothing may break on the way.
grep -q 'Exception' "$T"/*.log && { BAD=1; echo "PROBLEM: exceptions"; }
[ $BAD = 0 ] && echo "PASS" || { echo "FAIL"; exit 1; }
