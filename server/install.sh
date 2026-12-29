# Whoever tried it with ./start.sh first goes on in the same world.
if [ -d world ] && [ -z "$(ls -A "$TO/world")" ]; then
  cp -r world/. "$TO/world/"
  echo "The world from here is in $TO/world now, and the server goes on with it there."
fi
#!/bin/sh
# Installs the Cloudwall server as a service that starts with the computer, or brings an installed one up to date. The world and
# the settings stay as they are. Run it with: sudo ./install.sh
set -e
cd "$(dirname "$0")"
TO="${CLOUDWALL_TO:-/opt/cloudwall}"
[ "$(id -u)" = 0 ] || { echo "Run it with sudo: sudo ./install.sh"; exit 1; }
command -v systemctl >/dev/null || { echo "This computer has no systemd. Use ./start.sh instead."; exit 1; }
[ -f cloudwall-server.x86_64 ] || { echo "cloudwall-server.x86_64 is missing here. Unpack the whole archive first."; exit 1; }
[ "$(pwd -P)" != "$(readlink -f "$TO")" ] || { echo "Unpack the archive somewhere else than in $TO, and run it there."; exit 1; }

! pgrep -f "$(pwd)/server.cfg" >/dev/null 2>&1 || { echo "The server still runs here. Stop ./start.sh with Ctrl+C first."; exit 1; }

id cloudwall >/dev/null 2>&1 || useradd --system --home-dir "$TO" --shell /usr/sbin/nologin cloudwall
systemctl stop cloudwall 2>/dev/null || true
mkdir -p "$TO/world"
# Only what belongs to the game is replaced.
rm -rf "$TO/data_Cloudwall_linuxbsd_x86_64"
cp -r cloudwall-server.x86_64 cloudwall-server.pck data_Cloudwall_linuxbsd_x86_64 start.sh server.cfg.example README.txt "$TO/"
[ -f "$TO/server.cfg" ] || cp "$([ -f server.cfg ] && echo server.cfg || echo server.cfg.example)" "$TO/server.cfg"
# Whoever tried it with ./start.sh first goes on in the same world.
if [ -d world ] && [ -z "$(ls -A "$TO/world")" ]; then
  cp -r world/. "$TO/world/"
  echo "The world from here is in $TO/world now, and the server goes on with it there."
fi
chmod 755 "$TO/start.sh" "$TO/cloudwall-server.x86_64"
chown -R root:root "$TO"
chown -R cloudwall:cloudwall "$TO/world"
# The password is in there.
chown root:cloudwall "$TO/server.cfg"
chmod 640 "$TO/server.cfg"

cat > /etc/systemd/system/cloudwall.service <<UNIT
[Unit]
Description=Cloudwall server
Wants=network-online.target
After=network-online.target

[Service]
User=cloudwall
WorkingDirectory=$TO
ExecStart=$TO/start.sh
Environment=HOME=$TO/world
Restart=on-failure
RestartSec=10
RestartPreventExitStatus=2
# It saves the world before it ends.
TimeoutStopSec=90
NoNewPrivileges=true
ProtectSystem=strict
ProtectHome=true
PrivateTmp=true
ReadWritePaths=$TO/world

[Install]
WantedBy=multi-user.target
UNIT
systemctl daemon-reload
systemctl enable --quiet cloudwall
systemctl start cloudwall
sleep 5
systemctl --no-pager --lines 5 status cloudwall || true
PORT=$(sed -n 's/^ *port *= *\([0-9]*\).*/\1/p' "$TO/server.cfg")
echo
echo "The settings are in $TO/server.cfg. After a change: sudo systemctl restart cloudwall"
grep -q '^ *password *= *[^ ]' "$TO/server.cfg" || echo "There is no password yet, so anyone can join. Set one there."
echo "Players need UDP port ${PORT:-7777} to be open. With ufw: sudo ufw allow ${PORT:-7777}/udp"
echo "What the server says: journalctl -u cloudwall -f"
