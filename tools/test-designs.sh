#!/bin/bash
# Builds a ship piece by piece with the buttons of the build menu, saves it as a design, takes it apart and has a larger one built, which then can fly.
# After the next start the design must still be there. PICTURES: a folder for pictures.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8611}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
BAD=0
SEE=(--headless); [ -n "$PICTURES" ] && SEE=(--position 2000,50)
"$G" --headless --path game -- --server --shortcuts --map testland --tame --no-islands --no-caves --weather clear --time 0.4 --start 0 --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 & ready "$T/server.log"
for part in build again; do
  timeout 120 "$G" "${SEE[@]}" --path game -- --settings "$W/settings.cfg" --design-check $part --pictures "$PICTURES" --key "$W/a.key" --port $PORT > "$T/$part.log" 2>&1
  grep -a "\[design\]" "$T/$part.log"
  grep -q "\[design\] PASS" "$T/$part.log" || { BAD=1; echo "PROBLEM: $part"; tail -n 8 "$T/$part.log"; }
  grep -aE "^(ERROR|SCRIPT ERROR|E )" "$T/$part.log" | sort | uniq -c | head -5
done
grep -aE "Exception|^ +at Cloudwall" "$T/server.log" | head -5
[ $BAD = 0 ] && echo "PASS: an airship can be built with the menu, and saved as a design" || { echo "FAIL"; exit 1; }
