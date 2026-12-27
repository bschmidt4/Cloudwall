#!/bin/bash
# The same as test-puzzles.sh for rolling balls, light and mirrors, fire and water, and voices.
SEED="${SEED:-5}" KINDS="Balls,Beams,Elements,Voices" exec bash "$(dirname "$0")/test-puzzles.sh" "${1:-8301}"
