#!/bin/bash
# Makes what others get: build/cloudwall-server-linux.tar.gz and build/cloudwall-windows.zip.
cd "$(dirname "$0")/.." || exit 1
G="${GODOT:?Set GODOT to the Godot console executable}"
set -e
# The one with a console waits for helpers of the compiler, which stay for a quarter of an hour.
[ -f "${G/_console.exe/.exe}" ] && G="${G/_console.exe/.exe}"
rm -rf build/linux-server build/windows-game build/cloudwall-server build/Cloudwall
mkdir -p build/linux-server build/windows-game
"$G" --headless --path game --export-release "Linux Server" ../build/linux-server/cloudwall-server.x86_64 > build/linux.log 2>&1
"$G" --headless --path game --export-release "Windows Game" ../build/windows-game/Cloudwall.exe > build/windows.log 2>&1
for f in linux-server/cloudwall-server.x86_64 linux-server/cloudwall-server.pck linux-server/data_Cloudwall_linuxbsd_x86_64/Cloudwall.dll windows-game/Cloudwall.exe windows-game/Cloudwall.pck windows-game/data_Cloudwall_windows_x86_64/Cloudwall.dll; do
  [ -s "build/$f" ] || { echo "build/$f is missing. See build/linux.log and build/windows.log"; exit 1; }
done
cp server/* build/linux-server/
cp docs/friends/HOW-TO-PLAY.txt docs/friends/BENCHMARK.bat build/windows-game/
# Windows doesn't know which files are programs, so all of them are marked as such.
tar -C build -czf build/cloudwall-server-linux.tar.gz --owner=0 --group=0 --mode=755 --transform 's,^linux-server,cloudwall-server,' linux-server
rm -f build/cloudwall-windows.zip
powershell -NoProfile -Command "Compress-Archive -Path build/windows-game -DestinationPath build/cloudwall-windows.zip"
ls -la build/*.gz build/*.zip
