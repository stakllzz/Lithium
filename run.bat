@echo off
setlocal EnableExtensions
cd /d "%~dp0"
title Lithium Launcher - Run

rem ---------- ANSI colors (Windows 10+) ----------
for /f %%e in ('echo prompt $E^| cmd') do set "ESC=%%e"
set "C_RST=%ESC%[0m"
set "C_DIM=%ESC%[90m"
set "C_CYN=%ESC%[96m"
set "C_GRN=%ESC%[92m"
set "C_RED=%ESC%[91m"
set "C_BLD=%ESC%[1m"

cls
echo.
echo %C_CYN%  +--------------------------------------------------+%C_RST%
echo %C_CYN%  ^|%C_RST%   %C_BLD%LITHIUM LAUNCHER%C_RST%  %C_DIM%-%C_RST%  dev run                        %C_CYN%^|%C_RST%
echo %C_CYN%  +--------------------------------------------------+%C_RST%
echo.

if exist "%USERPROFILE%\dotnet\dotnet.exe" (
    set "DOTNET_ROOT=%USERPROFILE%\dotnet"
    set "PATH=%USERPROFILE%\dotnet;%PATH%"
)
where dotnet >nul 2>nul
if errorlevel 1 goto nodotnet

echo  %C_CYN%[1/2]%C_RST% Building %C_DIM%(Release)%C_RST%...
echo.
rem Build, then start the launcher as a SEPARATE process: otherwise it stays a child of this
rem console and closing the run.bat window would kill the launcher (and the game with it).
dotnet build src\Lithium.Launcher -c Release -o dist\dev --nologo -v q
if errorlevel 1 goto fail

echo.
echo  %C_CYN%[2/2]%C_RST% Starting launcher...
start "" "dist\dev\LithiumLauncher.exe"
echo        %C_GRN%OK%C_RST%  launched
echo.
timeout /t 2 /nobreak >nul
exit /b 0

:nodotnet
echo  %C_RED%.NET 8 SDK was not found.%C_RST%
echo.
echo   Install it with:
echo     winget install Microsoft.DotNet.SDK.8
echo.
pause
exit /b 1

:fail
echo.
echo %C_RED%  +--------------------------------------------------+%C_RST%
echo %C_RED%  ^|   BUILD FAILED%C_RST%
echo %C_RED%  +--------------------------------------------------+%C_RST%
echo.
echo   Copy the error text above and send it for a fix.
echo.
pause
exit /b 1
