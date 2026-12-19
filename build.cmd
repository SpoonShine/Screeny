@echo off
setlocal
cd /d "%~dp0"
set "GCC=C:\msys64\ucrt64\bin\gcc.exe"
if not exist "%GCC%" (
    where gcc.exe >nul 2>nul || (echo MinGW-w64 GCC not found. & exit /b 1)
    set "GCC=gcc.exe"
)
"%GCC%" -std=c11 -O2 -municode -mwindows -o RegionRecorder.exe RegionRecorder.c -luser32 -lgdi32 -lshell32 -lwinmm -ladvapi32
exit /b %errorlevel%
