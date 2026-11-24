@echo off
rem Opens the CmdOps panel. Runs only when you start it; nothing is set to autostart.
start "" powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0CmdOps.ps1"
