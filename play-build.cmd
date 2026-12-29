@echo off
rem Plays the last finished build (build\windows-game, made by tools/release.sh), whatever is being worked on meanwhile. It has a world of its own.
setlocal
cd /d "%~dp0"
set "EXE=%~dp0build\windows-game\Cloudwall.exe"
if not exist "%EXE%" (echo There is no finished build yet. & pause & exit /b 1)
netstat -ano -p UDP | findstr /C:":7779 " >nul && goto play
if not exist saves mkdir saves
rem The one before tells why it ended, if that was a crash.
move /y build\server.log build\server-before.log >nul 2>&1
start "Cloudwall server - close this window to stop" /min cmd /c ""%EXE%" --headless -- --server --shortcuts --admins everyone --port 7779 --world "%~dp0saves\build.db" > build\server.log 2>&1"
echo The world is being prepared. That takes about 15 seconds.
for /l %%i in (1,1,60) do (
  findstr /C:"[server] map" build\server.log >nul 2>&1 && goto play
  ping -n 2 127.0.0.1 >nul
)
echo The server did not start. See build\server.log & pause & exit /b 1
:play
if not "%~1"=="noclient" start "" "%EXE%" -- --port 7779
