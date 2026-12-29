@echo off
setlocal EnableExtensions

set "PLUGIN_DIR=%~dp0"
set "REPACKER=%PLUGIN_DIR%tools\FlatLevelRepacker.exe"
set "OUT_DIR=%PLUGIN_DIR%FlatRepackedLevels"

if not exist "%REPACKER%" (
    echo [ERROR] Missing "%REPACKER%".
    echo Make sure the FlatBridge tools\ folder is extracted next to this script.
    pause
    exit /b 1
)

if "%~1"=="" (
    echo Drag and drop your flat Human Fall Flat folder ^(or Human.exe / Human_Data^) onto this .bat file.
    echo Repacked levels and thumbnails will be written to:
    echo   "%OUT_DIR%"
    echo.
    pause
    exit /b 1
)

set "INPUT=%~1"
:strip_input_slash
if "%INPUT:~-1%"=="\" (
    set "INPUT=%INPUT:~0,-1%"
    goto :strip_input_slash
)

set "PARENT=%~dp1"
:strip_parent_slash
if "%PARENT:~-1%"=="\" (
    set "PARENT=%PARENT:~0,-1%"
    goto :strip_parent_slash
)

set "FLAT_DATA="
if exist "%INPUT%\Human_Data\globalgamemanagers" (
    set "FLAT_DATA=%INPUT%\Human_Data"
) else if exist "%INPUT%\globalgamemanagers" (
    set "FLAT_DATA=%INPUT%"
) else if exist "%PARENT%\Human_Data\globalgamemanagers" (
    set "FLAT_DATA=%PARENT%\Human_Data"
) else if exist "%PARENT%\globalgamemanagers" (
    set "FLAT_DATA=%PARENT%"
)

if "%FLAT_DATA%"=="" (
    echo [ERROR] Could not locate Flat Human_Data\globalgamemanagers from:
    echo   "%INPUT%"
    echo Drop the Human Fall Flat installation folder, Human.exe, or Human_Data folder.
    echo.
    pause
    exit /b 1
)

echo Source : "%FLAT_DATA%"
echo Output : "%OUT_DIR%"
echo.

"%REPACKER%" repack-all "%FLAT_DATA%" "%OUT_DIR%" --jobs 4
set "RC=%ERRORLEVEL%"

echo.
if %RC% equ 0 (
    echo [DONE] Flat levels and thumbnails repacked successfully!
) else (
    echo [FAILED] FlatLevelRepacker exited with code %RC%.
)
pause
exit /b %RC%
