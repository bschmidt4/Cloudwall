#!/bin/bash
# Takes a picture of every window of the game and saves them in the folder PICTURES. PARTS can be some of menus, windows, ship and cracks, or speed, which tells how long the graphics card needs, and SIZE that of the window.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
: "${PICTURES:?Set PICTURES to a folder for the pictures}"
PORT="${1:-8651}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --shortcuts --admins everyone --map testland --no-caves --weather clear --time 0.4 --start 0 --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 & ready "$T/server.log"
BAD=0
paint() {
  timeout 55 "$G" --audio-driver Dummy --path game --position 2000,50 ${SIZE:+--resolution $SIZE} -- --ui-show $1 --pictures "$PICTURES" --key "$W/$1.key" --port $PORT > "$T/$1.log" 2>&1
}
for part in ${PARTS:-menus windows ship cracks}; do paint $part & P="$P $!"; done; wait $P
for part in ${PARTS:-menus windows ship cracks}; do
  grep -aE "\[ui\]|ERROR|Exception|^ +at Cloudwall" "$T/$part.log" | grep -vE "BUG: Unref|RID alloc|Pages in use" | sort | uniq -c | head -20
  grep -q "\[ui\] PASS" "$T/$part.log" || { BAD=1; echo "PROBLEM: $part"; tail -n 8 "$T/$part.log"; }
done
exit $BAD
