#!/bin/bash
# Builds everything, then runs the unit tests and every game check side by side. With "load", also runs the
# 200-player load test with 20,000 pieces, 2,000 logs, 300 animals and 200 fires in the rain afterwards, on its own so that nothing disturbs the timing. Logs go to the folder it prints.
cd "$(dirname "$0")/.." || exit 1
. tools/ready.sh
G="${GODOT:?Set GODOT to the Godot console executable}"
P="${PORT:-8800}"
D=$(mktemp -d); W=$(cygpath -m "$D" 2>/dev/null || echo "$D")
echo "logs: $W"
for project in game tests/Cloudwall.Tests "tools/Cloudwall.Bots -c Release"; do
  dotnet build $project 2>&1 | grep -E ' error |[1-9][0-9]* Warning' | sort -u | tee -a "$D/build.txt"
done
[ -s "$D/build.txt" ] && { echo "FAIL build"; exit 1; }
BOTS=(dotnet tools/Cloudwall.Bots/bin/Release/net10.0/Cloudwall.Bots.dll)
island() {
  "$G" --headless --path game -- --server --map island --port $1 > "$D/island-server.txt" 2>&1 & local s=$!
  ready "$D/island-server.txt"
  "${BOTS[@]}" proxy --listen $(($1+1)) --port $1 --latency 100 --loss 2 > /dev/null 2>&1 & local q=$! w=()
  sleep 1
  for n in A B; do timeout 80 "$G" --headless --path game -- --autopilot --seconds 35 --name $n --port $(($1+1)) & w+=($!); done
  wait "${w[@]}"; kill $s $q
}
declare -A JOBS
dotnet tests/Cloudwall.Tests/bin/Debug/net10.0/Cloudwall.Tests.dll > "$D/unit.txt" 2>&1 & JOBS[unit]=$!
for script in tools/test-*.sh; do
  t=$(basename "$script" .sh); t=${t#test-}
  [ $t = all ] && continue
  P=$((P+10)); bash "$script" $P > "$D/$t.txt" 2>&1 & JOBS[$t]=$!
done
island $((P+10)) > "$D/island.txt" 2>&1 & ISLAND=$!
BAD=0
for t in "${!JOBS[@]}"; do wait ${JOBS[$t]} && echo "PASS $t" || { echo "FAIL $t"; BAD=1; grep -E 'PROBLEM|FAIL|failed ' "$D/$t.txt" | head -5; }; done
wait $ISLAND
smooth() { [ "$(grep -c 'corrections=0 ' "$D/island.txt")" = 2 ]; }
if ! smooth; then
  # It measures timing, and with everything else running the game can fall behind. On its own there is no excuse.
  echo "island was not smooth beside the other checks, so once more on its own:"; grep RESULT "$D/island.txt"
  island $((P+20)) > "$D/island.txt" 2>&1
fi
smooth && echo "PASS island" || { echo "FAIL island"; BAD=1; grep RESULT "$D/island.txt"; }
if [ "$1" = load ]; then
  "$G" --headless --path game -- --server --map land --start 0 --pieces 20000 --logs 2000 --rolling 30 --animals 300 --fires 200 --weather rain --metrics "$W/load.csv" --world "$W/load.db" --port $((P+30)) > "$D/load-server.txt" 2>&1 & S=$!
  ready "$D/load-server.txt"
  "${BOTS[@]}" proxy --listen $((P+31)) --port $((P+30)) --latency 100 --loss 2 > /dev/null 2>&1 & Q=$!
  sleep 1
  "${BOTS[@]}" --port $((P+31)) --count 200 --scenario crowd --seconds 36 2>&1 | grep RESULT
  kill $S $Q
  # 99% of updates in time and nobody lost once all have joined. Under 32 KB/s for each player from ten seconds later:
  # until then they are still downloading the houses around them, which happens once.
  awk -F, 'NR==1 {print} $2==200 {print; n++; if ($6 < 99 || $8 > 0 || (n > 1 && $7 > 32)) bad=1} END {exit !(n > 2 && !bad)}' "$D/load.csv" && echo "PASS load" || { echo "FAIL load"; BAD=1; }
fi
exit $BAD
