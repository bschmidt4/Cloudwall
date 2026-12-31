#!/bin/bash
# Rocks on islands are solid where they are drawn, and the ways to what they hide can be walked. All kinds of them at the same time, in about ten seconds.
cd "$(dirname "$0")/.." || exit 1
G="${GODOT:?Set GODOT to the Godot console executable}"
T=$(mktemp -d); trap 'rm -rf "$T"' EXIT
FORMS="arch cave pillars islets hanging spores"; BAD=0
for f in $FORMS; do timeout 100 "$G" --headless --path game -- --rocks --only $f > "$T/$f.log" 2>&1 & done
wait
for f in $FORMS; do
  grep "\[rocks\] [A-Z][a-z]*:" "$T/$f.log"
  grep -q "RESULT problems=0" "$T/$f.log" || { BAD=1; echo "PROBLEM: $f"; grep -aE "PROBLEM|Exception|^ +at Cloudwall" "$T/$f.log" | cut -c1-300 | head -12; }
done
[ $BAD = 0 ] && echo "PASS: rocks are where they are seen, and lead to where they should" || { echo "FAIL"; exit 1; }
