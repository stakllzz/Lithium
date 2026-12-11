@echo off
setlocal EnableExtensions
cd /d "%~dp0"
title Lithium Launcher - Build

rem ---------- ANSI colors (Windows 10+) ----------
for /f %%e in ('echo prompt $E^| cmd') do set "ESC=%%e"
set "C_RST=%ESC%[0m"
set "C_DIM=%ESC%[90m"
set "C_CYN=%ESC%[96m"
set "C_GRN=%ESC%[92m"
set "C_YLW=%ESC%[93m"
set "C_RED=%ESC%[91m"
set "C_BLD=%ESC%[1m"

cls
echo.
echo %C_CYN%  +--------------------------------------------------+%C_RST%
echo %C_CYN%  ^|%C_RST%   %C_BLD%LITHIUM LAUNCHER%C_RST%  %C_DIM%-%C_RST%  release build  %C_DIM%(win-x64)%C_RST%     %C_CYN%^|%C_RST%
echo %C_CYN%  +--------------------------------------------------+%C_RST%
echo.

rem ---------- Step 1: SDK ----------
echo  %C_CYN%[1/3]%C_RST% Checking .NET SDK...
if exist "%USERPROFILE%\dotnet\dotnet.exe" (
    set "DOTNET_ROOT=%USERPROFILE%\dotnet"
    set "PATH=%USERPROFILE%\dotnet;%PATH%"
    echo        %C_DIM%using user-local SDK: %USERPROFILE%\dotnet%C_RST%
)
where dotnet >nul 2>nul
if errorlevel 1 goto nodotnet
for /f %%v in ('dotnet --version 2^>nul') do set "SDKVER=%%v"
echo        %C_GRN%OK%C_RST%  .NET SDK %SDKVER%
echo.

rem ---------- Step 2: publish ----------
echo  %C_CYN%[2/3]%C_RST% Compiling and publishing %C_DIM%(self-contained, single file)%C_RST%...
echo        %C_DIM%this can take a minute on the first run%C_RST%
echo.
set "T0=%TIME%"
dotnet publish src\Lithium.Launcher -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist\win-x64 --nologo -v q
if errorlevel 1 goto fail
echo.
if exist LICENSE (
    copy /y LICENSE dist\win-x64\LICENSE >nul
) else (
    echo        %C_YLW%WARNING%C_RST%  LICENSE not found, the archive will be built without it
)
echo        %C_GRN%OK%C_RST%  published to dist\win-x64
echo.

rem ---------- Step 3: zip ----------
echo  %C_CYN%[3/3]%C_RST% Packing zip archive...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Compress-Archive -Path 'dist\win-x64\*' -DestinationPath 'dist\LithiumLauncher-win-x64.zip' -Force"
if errorlevel 1 goto fail
echo        %C_GRN%OK%C_RST%  archive created
echo.

rem ---------- Elapsed time ----------
set "T1=%TIME%"
call :elapsed "%T0%" "%T1%"

echo %C_GRN%  +--------------------------------------------------+%C_RST%
echo %C_GRN%  ^|   BUILD SUCCEEDED%C_RST%  %C_DIM%(%ELAPSED%)%C_RST%
echo %C_GRN%  +--------------------------------------------------+%C_RST%
echo.
echo   %C_BLD%EXE:%C_RST% %~dp0dist\win-x64\LithiumLauncher.exe
echo   %C_BLD%ZIP:%C_RST% %~dp0dist\LithiumLauncher-win-x64.zip
echo.
choice /c YN /n /m "  Open the output folder? [Y/N] "
if not errorlevel 2 explorer "%~dp0dist\win-x64"
exit /b 0

:nodotnet
echo        %C_RED%FAILED%C_RST%  .NET 8 SDK was not found.
echo.
echo   Install it with:
echo     %C_YLW%winget install Microsoft.DotNet.SDK.8%C_RST%
echo.
pause
exit /b 1

:fail
echo.
echo %C_RED%  +--------------------------------------------------+%C_RST%
echo %C_RED%  ^|   BUILD FAILED%C_RST%
echo %C_RED%  +--------------------------------------------------+%C_RST%
echo.
echo   See the error above. If it is a bug, please open an issue:
echo   https://github.com/stakllzz/Lithium/issues
echo.
pause
exit /b 1

rem ---------- helper: elapsed time between two %TIME% values ----------
:elapsed
setlocal
set "a=%~1"
set "b=%~2"
call :tocs "%a%" s1
call :tocs "%b%" s2
set /a d=s2-s1
if %d% lss 0 set /a d+=86400
set /a m=d/60, s=d%%60
if %m% gtr 0 (set "r=%m%m %s%s") else (set "r=%s%s")
endlocal & set "ELAPSED=%r%"
exit /b

:tocs
set "t=%~1"
set "t=%t: =0%"
set /a h=1%t:~0,2%-100, mi=1%t:~3,2%-100, se=1%t:~6,2%-100
set /a %2=h*3600+mi*60+se
exit /b
