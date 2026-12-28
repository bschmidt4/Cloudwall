#!/usr/bin/env bash
# Models everything in art/kit with Blender and brings it into the game as game/assets/models/kit.res.
#
#   tools/bake-kit.sh           makes all of it anew from art/kit/kit.py
#   tools/bake-kit.sh --keep    uses art/kit/kit.blend as it is, for when it was changed by hand
#
# BLENDER is the program to use, 5.3 or newer. GODOT is the one of Godot.
set -euo pipefail
cd "$(dirname "$0")/.."
BLENDER="${BLENDER:-$(command -v blender || ls -d "${LOCALAPPDATA:-/nowhere}"/Programs/Blender/blender-*/blender.exe 2>/dev/null | tail -1 || true)}"
GODOT="${GODOT:-godot}"
[ -n "$BLENDER" ] || { echo "Blender is not there. Say where it is with BLENDER=..."; exit 1; }
if [ "${1:-}" = --keep ]; then
    "$BLENDER" --background art/kit/kit.blend --python-exit-code 1 --python art/kit/kit.py -- --keep | grep '^\[kit\]'
else
    "$BLENDER" --background --factory-startup --python-exit-code 1 --python art/kit/kit.py | grep '^\[kit\]'
fi
dotnet build game -v q --nologo >/dev/null
"$GODOT" --path game --headless -- --bake "$PWD/art" --only kit | grep '^\[bake\]'
