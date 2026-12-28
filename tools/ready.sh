# For the test scripts. Waits until a server says in its log that it is ready, however busy the computer is.
# The second number is for logs that several servers wrote to one after the other: how many must have been ready.
ready() {
  local i
  for ((i = 0; i < 300; i++)); do
    [ "$(grep -c '\[server\] map .* on port' "$1" 2>/dev/null)" -ge "${2:-1}" ] 2>/dev/null && return 0
    # One that failed to start will not get ready any more.
    grep -q "ServerMain._Ready()" "$1" 2>/dev/null && break
    sleep 0.1
  done
  echo "the server did not get ready:"; tail -n 8 "$1"
  return 1
}
# heard LOG NAME…: whether whoever played with --sounds heard all of these.
heard() {
  local log=$1 n bad=0; shift
  for n in "$@"; do grep -a "\[sounds\]" "$log" | grep -q "[] ]$n=" || { echo "PROBLEM: $(basename "$log" .log) never heard $n"; bad=1; }; done
  return $bad
}
