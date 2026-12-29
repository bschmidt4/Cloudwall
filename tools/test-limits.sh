#!/bin/bash
# Every body goes through a fight with every kind of a weapon. No joint may go further than it can, arms, hands and blades stay out of the body, and
# nothing jumps from one moment to the next. All bodies at the same time, in about ten seconds.
# To see one moment from all sides: godot --path game -- --limits --only man/spear --log thrust --look 0.37 --pictures look.png
cd "$(dirname "$0")/.." || exit 1
G="${GODOT:?Set GODOT to the Godot console executable}"
T=$(mktemp -d); trap 'rm -rf "$T"' EXIT
BODIES="man woman bandit guard chief trader archer"; BAD=0
for b in $BODIES; do timeout 100 "$G" --headless --path game -- --limits --only $b > "$T/$b.log" 2>&1 & done
wait
for b in $BODIES; do
  grep -q "RESULT problems=0" "$T/$b.log" && { echo "$b $(grep -o 'frames=.*' "$T/$b.log")"; continue; }
  BAD=1; echo "PROBLEM: $b"; grep -aE "BAD|Exception|^ +at Cloudwall" "$T/$b.log" | cut -c1-300 | head -12
done
[ $BAD = 0 ] && echo "PASS: joints stay within their limits, and arms out of the body" || { echo "FAIL"; exit 1; }
