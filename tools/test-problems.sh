#!/bin/bash
# Tells about a problem with the real window, crashes, and sends what happened at the next start. Looks at what the server keeps of it.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-8611}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
BAD=0
bad() { BAD=1; echo "PROBLEM: $1"; }
SEE=(--headless); [ -n "$PICTURES" ] && SEE=()
"$G" --headless --path game -- --server --password "open sesame" --map testland --tame --no-islands --no-caves --weather clear --time 0.4 --start 0 --world "$W/world.db" --port $PORT > "$T/server.log" 2>&1 & ready "$T/server.log"
mkdir "$T/diary"
for part in tell crash after; do
  timeout 100 "$G" "${SEE[@]}" --path game -- --problem-check $part --diary "$W/diary" --pictures "$PICTURES" --key "$W/a.key" --port $PORT > "$T/$part.log" 2>&1
  grep -a "\[problem\]" "$T/$part.log"
  grep -q "\[problem\] PASS" "$T/$part.log" && ! grep -q "\[problem\] PROBLEM" "$T/$part.log" || { bad "$part"; tail -n 8 "$T/$part.log"; }
done
sleep 1
F="$T/world-problems"
[ "$(ls "$F"/*.txt 2>/dev/null | wc -l)" = 2 ] || bad "the server kept $(ls "$F" 2>&1)"
[ "$(ls "$F"/*.jpg 2>/dev/null | wc -l)" = 1 ] || bad "there is no picture"
[ "$(stat -c %s "$F"/*.jpg 2>/dev/null || echo 0)" -gt 8000 ] || bad "the picture is too small"
N=$(grep -l "The tree hangs in the air" "$F"/*.txt); C=$(grep -l "the game stopped by itself" "$F"/*.txt)
for text in "From:     Ann" "protocol" "Something broke with" "In the world"; do grep -q "$text" "$N" || bad "the note says nothing of \"$text\""; done
grep -q "Just before the end" "$C" || bad "the crash says nothing of the end"
for text in "open sesame" "10.1.2.3" "127.0.0.1" "$(basename "$HOME")"; do grep -qri "$text" "$F" "$T/diary" && bad "\"$text\" was sent or kept"; done
[ -z "$(ls "$T/diary")" ] || bad "the diary holds $(ls "$T/diary")"
[ $BAD = 1 ] && cat "$N" "$C"
[ $BAD = 0 ] && echo "PASS: a note with a picture and a crash both reach the server" || { echo "FAIL"; exit 1; }
