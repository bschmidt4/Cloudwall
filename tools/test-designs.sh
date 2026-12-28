#!/bin/bash
# Builds a ship piece by piece with the buttons of the build menu, saves it as a design, takes it apart and has a larger one built, which then can fly.
# After the next start the design must still be there. Someone else has the largest design built. PICTURES: a folder for pictures.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8611}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
BAD=0; mkdir "$T/a" "$T/b" # Designs lie beside the settings
SEE=(--headless); [ -n "$PICTURES" ] && SEE=(--position 2000,50)
# Two servers, as both would build on the same spot
for i in 0 1; do
  "$G" --headless --path game -- --server --shortcuts --map testland --tame --no-islands --no-caves --weather clear --time 0.4 --start 0 --world "$W/world$i.db" --port $((PORT + i * 200)) > "$T/server$i.log" 2>&1 &
done
ready "$T/server0.log"; ready "$T/server1.log"
play() { # part key port
  timeout 120 "$G" "${SEE[@]}" --path game -- --settings "$W/$2/own.cfg" --design-check $1 --pictures "$PICTURES" --key "$W/$2.key" --port $3 > "$T/$1.log" 2>&1
}
play large b $((PORT + 200)) & LARGE=$!
play build a $PORT; play again a $PORT; wait $LARGE
for part in build again large; do
  grep -a "\[design\]" "$T/$part.log"
  grep -q "\[design\] PASS" "$T/$part.log" || { BAD=1; echo "PROBLEM: $part"; tail -n 8 "$T/$part.log"; }
  grep -aE "^(ERROR|SCRIPT ERROR|E )" "$T/$part.log" | sort | uniq -c | head -5
done
grep -aE "Exception|^ +at Cloudwall" "$T"/server?.log | head -5
[ $BAD = 0 ] && echo "PASS: an airship can be built with the menu, and saved as a design" || { echo "FAIL"; exit 1; }
