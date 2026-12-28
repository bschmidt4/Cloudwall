#!/bin/bash
# Makes a character with the mouse and the real buttons, joins with it, and comes back later wanting to be someone else, which must not work. Beside that, makes one from photos: from files, and from a camera made of paper.
# With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8611}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
BAD=0
SEE=(--headless); [ -n "$PICTURES" ] && SEE=()
"$G" --headless --path game -- --server --map testland --tame --no-islands --no-caves --weather clear --time 0.4 --start 0 --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 & ready "$T/server.log"
# Photos beside it, as they need no server
A=$(pwd -W 2>/dev/null || pwd)/tools/selfie
timeout 110 "$G" "${SEE[@]}" --path game -- --creator-check selfie --selfies "$A" --paper-camera "$A" --pictures "$PICTURES" > "$T/selfie.log" 2>&1 & PHOTOS=$!
tell() {
  grep -a "\[creator\]" "$T/$1.log"
  grep -q "\[creator\] PASS" "$T/$1.log" || { BAD=1; echo "PROBLEM: $1"; tail -n 8 "$T/$1.log"; }
  grep -aE "^(ERROR|SCRIPT ERROR|E )" "$T/$1.log" | sort | uniq -c | head -5
}
for part in make again; do
  timeout 100 "$G" "${SEE[@]}" --path game -- --settings "$W/settings.cfg" --creator-check $part --pictures "$PICTURES" --key "$W/a.key" --port $PORT > "$T/$part.log" 2>&1
  tell $part
done
wait $PHOTOS
tell selfie
[ $BAD = 0 ] && echo "PASS: people are who they made themselves, for good" || { echo "FAIL"; exit 1; }
