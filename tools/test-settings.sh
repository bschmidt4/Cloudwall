#!/bin/bash
# Changes every setting with the real windows, looks whether it counts at once, and whether it is still there after the next start.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8591}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
BAD=0
SEE=(--headless); [ -n "$PICTURES" ] && SEE=()
"$G" --headless --path game -- --server --shortcuts --map testland --tame --no-islands --no-caves --weather clear --time 0.4 --start 0 --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 & ready "$T/server.log"
# What someone else put there has to stay, and what makes no sense must not hurt.
printf '[join]\n\nname="Someone"\n\n[graphics]\n\nshadows="many"\nlines=-4\n\n[keys]\n\nE="Nonsense"\n' > "$T/settings.cfg"
for part in change again; do
  timeout 100 "$G" "${SEE[@]}" --path game -- --settings "$W/settings.cfg" --settings-check $part --pictures "$PICTURES" --key "$W/a.key" --port $PORT > "$T/$part.log" 2>&1
  grep -a "\[settings\]" "$T/$part.log"
  grep -q "\[settings\] PASS" "$T/$part.log" || { BAD=1; echo "PROBLEM: $part"; tail -n 8 "$T/$part.log"; }
  grep -aE "^(ERROR|SCRIPT ERROR|E )" "$T/$part.log" | sort | uniq -c | head -5
  grep -q 'name="Someone"' "$T/settings.cfg" || { BAD=1; echo "PROBLEM: the name is gone"; }
done
[ $BAD = 0 ] && echo "PASS: every setting counts at once and is there after a restart" || { echo "FAIL"; exit 1; }
