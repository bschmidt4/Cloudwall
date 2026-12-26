#!/bin/bash
# Opens a window among houses with the given number of pieces (2,000 by default) and prints how long frames take.
cd "$(dirname "$0")/.." || exit 1
G="${GODOT:?Set GODOT to the Godot console executable}"
PIECES="${1:-2000}"; PORT="${2:-7991}"
T=$(mktemp -d); W=$(cygpath -m "$T" 2>/dev/null || echo "$T")/world.db
trap 'kill $(jobs -p) 2>/dev/null; wait 2>/dev/null; rm -rf "$T"' EXIT
"$G" --headless --path game -- --server --map land --start 0 --pieces $PIECES --apart 16 --world "$W" --port $PORT > "$T/server.log" 2>&1 & sleep 4
timeout 60 "$G" --path game -- --autopilot --role looker --name looker --seconds 20 --port $PORT --frame-times ${PICTURE:+--snapshot "$PICTURE"} 2>&1 | grep -E 'frames\]|ERROR:|Exception' | grep -vE 'BUG: Unref|RID alloc|Pages in use'
