@echo off
set NoDefaultCurrentDirectoryInExePath=1
set DOTNET_CLI_TELEMETRY_OPTOUT=1
cd /d "%~dp0"
dotnet run --project src\NyPrinter.App -c Release
if errorlevel 1 pause
