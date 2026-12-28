#!/bin/sh
# Runs the Cloudwall server with the settings in server.cfg, and starts it again if it breaks down. Ctrl+C saves the world and stops it.
# Anything written after the command goes to the server too, for example: ./start.sh --backups
cd "$(dirname "$0")" || exit 1
SERVER="${CLOUDWALL_SERVER:-./cloudwall-server.x86_64}"
WAIT="${CLOUDWALL_WAIT:-5}"

if [ -z "$CLOUDWALL_SERVER" ]; then
  [ "$(uname -s) $(uname -m)" = "Linux x86_64" ] || { echo "This server only runs on 64 bit Linux on Intel or AMD processors."; exit 1; }
  chmod +x "$SERVER" 2>/dev/null
  if command -v ldconfig >/dev/null 2>&1 || [ -x /sbin/ldconfig ]; then
    PATH="$PATH:/sbin:/usr/sbin" ldconfig -p | grep -q 'libssl\.so' || { echo "OpenSSL is missing. On Debian and Ubuntu: sudo apt install openssl    On Fedora: sudo dnf install openssl-libs"; exit 1; }
  fi
fi
if [ ! -f server.cfg ]; then
  cp server.cfg.example server.cfg || exit 1
  chmod 600 server.cfg
  echo "The settings are in server.cfg now. Set a password there, then start the server again."
  [ -n "$CLOUDWALL_GO" ] || exit 0
fi

# So that no language packages have to be installed
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
STOPS=
stop() { STOPS=1; [ -n "$CHILD" ] && kill -TERM "$CHILD" 2>/dev/null; }
trap stop TERM INT HUP

while :; do
  "$SERVER" --headless -- --server --config "$(pwd)/server.cfg" "$@" &
  CHILD=$!
  wait "$CHILD"; CODE=$?
  # A signal ends the waiting, but the server may still be saving.
  while kill -0 "$CHILD" 2>/dev/null; do wait "$CHILD"; CODE=$?; done
  CHILD=
  [ -n "$STOPS" ] && exit 0
  # 2 means that the settings are wrong, so it would only fail again.
  case "$CODE" in 0 | 2) exit "$CODE" ;; esac
  echo "The server ended with $CODE. It starts again in $WAIT seconds. Ctrl+C stops that."
  sleep "$WAIT" &
  CHILD=$!
  wait "$CHILD"
  CHILD=
  [ -n "$STOPS" ] && exit 0
done
