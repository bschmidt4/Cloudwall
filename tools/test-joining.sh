#!/bin/bash
# Only those with the password get in, and a name belongs to the computer that used it first, also after the server starts again.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-7941}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
BAD=0
serve() { CLOUDWALL_PASSWORD="cloud nine" "$G" --headless --path game -- --server --map testland --tame --no-islands --weather clear --world "$W/world.db" --port $PORT > "$T/server$1.log" 2>&1 & SERVER=$!; ready "$T/server$1.log"; }
# What to call it, the key, the password, and what the log has to say
try() {
  timeout 60 "$G" --headless --path game -- --autopilot --seconds ${5:-14} --name Rover --key "$W/$2.key" --password "$3" --port $PORT > "$T/$1.log" 2>&1
  if grep -q "$4" "$T/$1.log"; then echo "$1: as it should"; else echo "PROBLEM $1"; tail -n 5 "$T/$1.log"; BAD=1; fi
}
serve 1
try "no password" own "" "needs a password" &
try "wrong password" own "cloud ten" "password is wrong" &
wait %2 %3
try "first here" own "cloud nine" "RESULT"
try "someone else" other "cloud nine" "belongs to another computer"
kill $SERVER; wait $SERVER 2>/dev/null
grep -q "cloud nine" "$T"/server*.log && { echo "PROBLEM: the password is in the log"; BAD=1; }
serve 2
try "someone else later" other "cloud nine" "belongs to another computer"
try "back again" own "cloud nine" "RESULT" 4
[ $BAD = 0 ] && echo "PASS" || { echo "FAIL"; exit 1; }
