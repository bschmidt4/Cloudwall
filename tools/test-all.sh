#!/bin/bash
# Builds everything, then runs the unit tests and every game check side by side. With "load-only" it runs only the load tests, and with "load" also the
# 200-player load tests with 20,000 pieces, 2,000 logs, 300 animals and 200 fires in the rain afterwards, on their own so that nothing
# disturbs the timing: first a peaceful crowd, then a battle in which everyone is armed, then a raid with cannons, powder and staffs, then a crowd in which everyone talks, then 60 of them on one cloud island, then 60 on ten ships, then everyone on their own way across the land. MAP=testland does it on the small land, and ONLY=ships only that one. Logs go to the folder it prints.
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
BAD=0
LAND="${MAP:-mainland}"
if [ "$1" != load-only ]; then
dotnet tests/Cloudwall.Tests/bin/Debug/net10.0/Cloudwall.Tests.dll > "$D/unit.txt" 2>&1 & JOBS[unit]=$!
for script in tools/test-*.sh; do
  t=$(basename "$script" .sh); t=${t#test-}
  # Suspicion goes by how steady an aim is, which it is not on a computer that is behind.
  [ $t = all ] || [ $t = suspicion ] && continue
  # Each starts three or more games. With all of them at once the computer falls behind, and they fail for no other reason.
  while [ "$(jobs -rp | wc -l)" -ge "${AT_ONCE:-12}" ]; do sleep 0.3; done
  P=$((P+10)); bash "$script" $P > "$D/$t.txt" 2>&1 & JOBS[$t]=$!
done
for t in "${!JOBS[@]}"; do wait ${JOBS[$t]} && echo "PASS $t" || { echo "FAIL $t"; BAD=1; grep -E -A6 'PROBLEM|FAIL|^failed ' "$D/$t.txt" | head -20; }; done
# It measures timing, so it runs alone.
island $((P+10)) > "$D/island.txt" 2>&1
# On a moving island rounding differs a little between computers, above all when sliding along walls. Nobody can see a correction of under 5 cm,
# and there may be only a few.
smooth() { [ "$(grep -cE 'corrections=(0 |[1-3] largest=0\.0[0-4][0-9]m)' "$D/island.txt")" = 2 ]; }
P=$((P+20)); bash tools/test-suspicion.sh $P > "$D/suspicion.txt" 2>&1 && echo "PASS suspicion" || { echo "FAIL suspicion"; BAD=1; tail -5 "$D/suspicion.txt"; }
smooth && echo "PASS island" || { echo "FAIL island"; BAD=1; grep RESULT "$D/island.txt"; }
fi
# The name of a scenario, and any other flags for its server, and where they start
load() {
  [ -z "$ONLY" ] || [ "$ONLY" = $1 ] || return
  "$G" --headless --path game -- --server --map "$LAND" ${3---start 0} --pieces 20000 --logs 2000 --rolling 30 ${2:-} --animals 300 --fires 200 --weather rain --metrics "$W/$1.csv" --world "$W/$1.db" --port $((P+30)) > "$D/$1-server.txt" 2>&1 & S=$!
  ready "$D/$1-server.txt"
  "${BOTS[@]}" proxy --listen $((P+31)) --port $((P+30)) --latency 100 --loss 2 > /dev/null 2>&1 & Q=$!
  sleep 1
  "${BOTS[@]}" --port $((P+31)) --count 200 --map "$LAND" --scenario $1 --seconds 36 > "$D/$1-bots.txt" 2>&1
  grep -E "RESULT|FIGHT|RAID|VOICES|ISLAND|SHIPS|PROBLEM" "$D/$1-bots.txt"
  kill -0 $S 2>/dev/null || { echo "PROBLEM: the server stopped by itself"; echo PROBLEM >> "$D/$1-bots.txt"; }
  kill $S $Q; wait $S $Q 2>/dev/null
  # 99% of updates in time and nobody lost once all have joined, or 97% in the seconds when all 200 of them arrive together (90% if they all talk meanwhile). Under 32 KB/s for each player from ten seconds later:
  # until then they are still downloading the houses around them, which happens once. Voices may take 16 KB/s more, if everyone talks all the time.
  awk -F, -v most=$([ $1 = voices ] && echo 48 || echo 32) -v first=$([ $1 = voices ] && echo 90 || echo 97) 'NR==1 {print} $2==200 {print; n++; if ($6 < (n > 1 ? 99 : first) || $8 > 0 || (n > 1 && $7 > most)) bad=1} END {exit !(n > 2 && !bad)}' "$D/$1.csv" && grep -q RESULT "$D/$1-bots.txt" && ! grep -q PROBLEM "$D/$1-bots.txt" && echo "PASS load $1" || { echo "FAIL load $1"; BAD=1; }
}
if [ "$1" = load ] || [ "$1" = load-only ]; then
  load crowd
  load battle --shortcuts
  load raid "--shortcuts --house-owner bot1"
  load voices
  load island "--shortcuts --island-seed 4"
  # 60 of them aboard ten ships that keep clear of each other
  load ships "--shortcuts --test-ships 10 --careful-ships"
  # From all starts, each on their own way
  load spread "" ""
fi
exit $BAD
