@echo off
setlocal
cd /d "%~dp0"

echo [Screeny] Publishing self-contained single-file app...
dotnet publish src\Screeny\Screeny.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o . --nologo
if errorlevel 1 (
  echo [Screeny] Build failed. Make sure .NET SDK 9 is installed.
  exit /b 1
)

if not exist "ffmpeg.exe" (
  echo [Screeny] Warning: ffmpeg.exe was not found next to Screeny.exe.
  echo [Screeny] Put ffmpeg.exe in this folder or a parent folder, or add it to PATH.
)

echo [Screeny] Done: Screeny.exe
endlocal
