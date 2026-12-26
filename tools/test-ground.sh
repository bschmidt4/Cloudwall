#!/bin/bash
# Thousands of people glide, fall, run and climb around on 50 cloud islands. Nobody may get through the ground from above.
cd "$(dirname "$0")/.." || exit 1
G="${GODOT:?Set GODOT to the Godot console executable}"
OUT=$(timeout 170 "$G" --headless --path game -- --server --map island --port "${1:-8161}" --ground-test 50 --each 60 2>&1); A=$?
grep -E '\[ground\]|ERROR:|Exception' <<< "$OUT" | cut -c1-500 | head -20
[ $A = 0 ] && grep -q 'through=0' <<< "$OUT" && echo "PASS: the ground of islands holds" || { echo "FAIL ($A)"; exit 1; }
