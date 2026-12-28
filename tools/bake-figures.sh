#!/usr/bin/env bash
# Sculpts the figureheads and other ship parts of art/figures with Blender and brings them into the game: game/assets/models/figures.res, and figure-*.res and
# emblem-*.res in game/assets/textures.
#
# BLENDER is the program to use, 5.3 or newer. GODOT is the one of Godot.
set -euo pipefail
cd "$(dirname "$0")/.."
BLENDER="${BLENDER:-$(command -v blender || ls -d "${LOCALAPPDATA:-/nowhere}"/Programs/Blender/blender-*/blender.exe 2>/dev/null | tail -1 || true)}"
GODOT="${GODOT:-godot}"
[ -n "$BLENDER" ] || { echo "Blender is not there. Say where it is with BLENDER=..."; exit 1; }
# Four at a time, as each needs a lot of memory
printf '%s\n' figures.py:Serpent,Stag figures.py:Raptor,Ram figures.py:Shark,Kraken shipparts.py:LongGun,Stout,Dragon shipparts.py:Carriage,Stand shipparts.py:Drum,Rosette shipparts.py:Bellows,Skull shipparts.py:Heart,Sunface |
    xargs -P 4 -I{} bash -c 'w={}; "$0" --background --factory-startup --python-exit-code 1 --python "art/figures/${w%%:*}" -- --only "${w##*:}" 2>&1 | grep -E "^\[figures\]|Error"' "$BLENDER"
dotnet build game -v q --nologo >/dev/null
"$GODOT" --path game --headless -- --bake "$PWD/art" --only figures | grep '^\[bake\]'
