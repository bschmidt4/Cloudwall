#!/bin/bash
# Finds, chooses, counts and makes things in the window for crafting with the mouse and the keyboard, and looks after a restart whether the favorites are still there.
# With PICTURES set to a folder, opens a window and takes pictures as well.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8621}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
BAD=0
SEE=(--headless); [ -n "$PICTURES" ] && SEE=(--audio-driver Dummy ${SIZE:+--resolution $SIZE})
"$G" --headless --path game -- --server --shortcuts --map testland --tame --no-islands --no-caves --weather clear --time 0.4 --start 0 --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 & ready "$T/server.log"
printf '[sound]\n\nvolume=0.5\n' > "$T/settings.cfg"
for part in make again; do
  timeout 100 "$G" "${SEE[@]}" --path game -- --settings "$W/settings.cfg" --making-check $part --pictures "$PICTURES" --key "$W/a.key" --port $PORT > "$T/$part.log" 2>&1
  grep -a "\[making\]" "$T/$part.log"
  grep -q "\[making\] PASS" "$T/$part.log" || { BAD=1; echo "PROBLEM: $part"; tail -n 8 "$T/$part.log"; }
  grep -aE "^(ERROR|SCRIPT ERROR|E )" "$T/$part.log" | sort | uniq -c | head -5
  grep -q 'volume=0.5' "$T/settings.cfg" || { BAD=1; echo "PROBLEM: the settings are gone"; }
done
[ $BAD = 0 ] && echo "PASS: everything is found and made without scrolling" || { echo "FAIL"; exit 1; }
