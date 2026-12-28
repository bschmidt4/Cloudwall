#!/bin/bash
# Whether everything that the game asks for has a recording, and whether someone who fells trees and someone who fights animals hear what they should.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8691}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
BAD=0
bad() { BAD=1; echo "PROBLEM: $*"; }
F=game/assets/sounds
# Every name that stands in the code. Those that are put together end in a dash, and there must be some that begin like that.
NAMES=$(grep -rhoE 'Sounds\.(At|Flat|Keep)\([^;]*;' game/client --include=*.cs | grep -oE '"[a-z][a-z-]+"' | tr -d '"' | sort -u)
MORE=$(grep -oE '\["[a-z-]+"\]' game/client/sounds/Sounds.cs | tr -d '["]'; grep -oE '"around-[a-z]+"' game/client/sounds/Surroundings.cs | tr -d '"')
SEEN=0
for n in $NAMES $MORE; do
  # Parts of names and names of ground
  case $n in *-) ls $F/$n* > /dev/null 2>&1 || bad "nothing begins with $n"; continue;; grass|stone|wood|gravel|water|leaves|sand|mud|snow) n=step-$n;; man|woman|pan|pot|dies|hurt|warns|strikes|effort) continue;; esac
  compgen -G "$F/$n.*" > /dev/null || compgen -G "$F/$n-[0-9]*" > /dev/null || bad "there is no recording of $n"
  SEEN=$((SEEN+1))
done
[ $SEEN -gt 100 ] || bad "only $SEEN names were found"
# Many players at once are no reason to hear nothing, but every one of these needs a server of its own.
for who in "cutter:--tame --build-anywhere" "slayer:--time 0.3"; do
  role=${who%%:*}
  "$G" --headless --path game -- --server --shortcuts --map testland --weather clear --start 1 ${who#*:} --world "$W/$role.db" --port $PORT > "$T/server-$role.log" 2>&1 & ready "$T/server-$role.log"
  timeout 110 "$G" --headless --path game -- --autopilot --role $role --name $role --key "$W/$role.key" --port $PORT --sounds "$W/$role.wav" > "$T/$role.log" 2>&1 &
  PORT=$((PORT+1))
done
for i in $(seq 230); do sleep 0.5; [ "$(grep -l "\[sounds\]" "$T"/{cutter,slayer}.log 2>/dev/null | wc -l)" = 2 ] && break; done
hears() {
  local role=$1; shift
  for n in "$@"; do grep -a "\[sounds\]" "$T/$role.log" | grep -q "[] ]$n=" || bad "the $role never heard $n"; done
  grep -aE "There is no sound|Exception" "$T/$role.log" | sort | uniq -c | head -5
  grep -aqE "There is no sound" "$T/$role.log" && BAD=1
  grep -a "\[sounds\]" "$T/$role.log" | cut -c1-700
  [ "$(grep -ao "at once [0-9]*" "$T/$role.log" | grep -o "[0-9]*")" -le 40 ] || bad "too many at once"
  [ "$(stat -c %s "$T/$role.wav" 2>/dev/null || echo 0)" -gt 2000000 ] || bad "nothing came out of the speakers of the $role"
}
hears cutter chop tree-cracks tree-falls mine boulder-breaks take-wood take-stone step-leaves man-effort around-wind
hears slayer boar-warns boar-strikes boar-hurt wolf-warns bear-warns bug-warns hit man-effort step-grass around-birds
[ $BAD = 0 ] && echo "PASS: there is a recording of all $SEEN names, and what happens is heard" || { echo "FAIL"; exit 1; }
