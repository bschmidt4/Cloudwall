@echo off
rem Starts a private server and opens the game. "play.cmd 2" opens two players.
setlocal
cd /d "%~dp0"
set "PATH=%ProgramFiles%\dotnet;%PATH%"
if not defined GODOT for /r "%LOCALAPPDATA%\Microsoft\WinGet\Packages" %%G in (Godot_v4.8-stable_mono_win64.exe) do if exist "%%G" set "GODOT=%%G"
if not defined GODOT (echo Godot 4.8 .NET was not found. Set GODOT to its full path. & pause & exit /b 1)
dotnet build game -v q -nologo || (pause & exit /b 1)
if not exist game\.godot\imported "%GODOT%" --headless --path game --import
netstat -ano -p UDP | findstr /C:":7777 " >nul && (echo A Cloudwall server is already running. Close its minimized window first. & pause & exit /b 1)
start "Cloudwall server - close this window to stop" /min "%GODOT:win64.exe=win64_console.exe%" --headless --path game -- --server --shortcuts --admins everyone
ping -n 4 127.0.0.1 >nul
set "ONE="
if "%~1"=="2" set "ONE= -- --name Player1"
start "" "%GODOT%" --path game%ONE%
if "%~1"=="2" start "" "%GODOT%" --path game -- --name Player2
