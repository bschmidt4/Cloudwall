@echo off
title Cloudwall benchmark
cd /d "%~dp0"
echo Measuring how fast this computer draws Cloudwall. This takes about ten minutes.
echo Four windows open one after another. Please close other games and leave the computer alone.
echo.
"%~dp0Cloudwall.exe" --headless -- --benchmark
echo.
echo Finished. Please send the file benchmark-results.txt to whoever gave you the game.
if exist benchmark-results.txt start "" notepad benchmark-results.txt
pause
