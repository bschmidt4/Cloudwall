#!/bin/bash
# The folder that goes to a Linux server: its settings count, wrong ones are explained, it starts again after it broke down, and it stays
# stopped when asked to end. Here it starts the game of this computer instead of the one for Linux. Windows can't pass such a request on to
# the server, so only on Linux this also checks that the world is saved then.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
PORT="${1:-7961}"; HERE=$(pwd)
T=$(mktemp -d)
trap 'kill $(jobs -p) 2>/dev/null; [ -f "$T/pid" ] && kill -9 $(cat "$T/pid") 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
BAD=0
ok() { if [ "$1" = 0 ]; then echo "ok: $2"; else echo "PROBLEM: not $2"; BAD=1; fi; }
cp server/* "$T/"
ENDS=-TERM; [ "$(uname -s)" = Linux ] || ENDS=-9
printf '#!/bin/bash\nshift 2\n"%s" --headless --path "%s/game" -- --map testland --tame --no-islands --weather clear "$@" &\necho $! > "%s/pid"\ntrap "kill %s $!" TERM\nwait $!; CODE=$?\nwhile kill -0 $! 2>/dev/null; do wait $!; CODE=$?; done\nexit $CODE\n' "$G" "$(cygpath -m "$HERE" 2>/dev/null || echo "$HERE")" "$T" "$ENDS" > "$T/run.sh"
chmod +x "$T"/*.sh
export CLOUDWALL_SERVER="$T/run.sh" CLOUDWALL_WAIT=1

"$T/start.sh" > "$T/first.log" 2>&1; ok $? "the first start ends by itself"
[ -f "$T/server.cfg" ]; ok $? "it made the settings"
echo "colour = red" >> "$T/server.cfg"
"$T/start.sh" > "$T/wrong.log" 2>&1; [ $? = 2 ] && grep -q 'there is no "colour"' "$T/wrong.log"; ok $? "a wrong setting is explained"
sed -e '/^colour/d' -e "s/^port = .*/port = $PORT/" -e 's/^password =.*/password = cloud nine/' "$T/server.cfg" > "$T/cfg" && mv "$T/cfg" "$T/server.cfg"

"$T/start.sh" > "$T/log" 2>&1 & START=$!
ready "$T/log" || BAD=1
join() { timeout 60 "$G" --headless --path game -- --autopilot --seconds 4 --name Rover --key "$(cygpath -m "$T" 2>/dev/null || echo "$T")/own.key" --password "$1" --port $PORT 2>&1; }
join wrong | grep -q "password is wrong"; ok $? "the password counts"
join "cloud nine" | grep -q RESULT; ok $? "whoever knows it gets in"
[ -f "$T/world/mainland.db" ]; ok $? "the world is beside the settings"
kill -9 $(cat "$T/pid")
ready "$T/log" 2; ok $? "it starts again after it broke down"
join "cloud nine" | grep -q RESULT; ok $? "one can join again"
kill -TERM $START; wait $START; ok $? "it ends when it is asked to"
[ $ENDS = -9 ] || { grep -q "was asked to stop" "$T/log"; ok $? "it saved the world before that"; }
[ "$(grep -c '\[server\] map .* on port' "$T/log")" = 2 ]; ok $? "it stays stopped"
grep -q "cloud nine" "$T/log" && { echo "PROBLEM: the password is in the log"; BAD=1; }
[ $BAD = 0 ] && echo "PASS: the server folder works" || { tail -n 15 "$T/log"; echo FAIL; exit 1; }
