@echo off
REM SharpWriter (#Writer) Build Script for Windows
REM Prerequisites: .NET 8 SDK or newer (https://dotnet.microsoft.com/download)
REM For the installer, see installer\README.md.

echo === #Writer (SharpWriter) Build ===
echo.

cd /d "%~dp0"

echo Restoring packages...
dotnet restore SharpWriter\SharpWriter.csproj
if errorlevel 1 goto :error

echo.
echo Building...
dotnet build SharpWriter\SharpWriter.csproj -c Release
if errorlevel 1 goto :error

echo.
echo Publishing self-contained Windows x64 build...
dotnet publish SharpWriter\SharpWriter.csproj -c Release -r win-x64 --self-contained -o publish\win-x64
if errorlevel 1 goto :error

echo.
echo === Build complete! ===
echo Executable: publish\win-x64\SharpWriter.exe
echo.
pause
goto :eof

:error
echo.
echo === Build FAILED ===
pause
