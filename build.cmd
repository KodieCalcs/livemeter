@echo off
setlocal
pushd "%~dp0" || exit /b 1

where dotnet >nul 2>nul
if errorlevel 1 (
    echo The .NET 10 SDK is required to build LiveMeter.
    echo Install it from https://dotnet.microsoft.com/download/dotnet/10.0
    set "build_result=1"
    goto finish
)

echo Building LiveMeter for Windows x64...
dotnet publish "LiveMeter.csproj" -c Release -o "%~dp0publish" --disable-build-servers -p:UseSharedCompilation=false
set "build_result=%errorlevel%"
if not "%build_result%"=="0" goto finish

echo.
echo Build complete: "%~dp0publish\LiveMeter.exe"
echo License notices are embedded in the executable: click LiveMeter or press F1.

:finish
if not "%build_result%"=="0" echo Build failed. See the message above.
popd
if /I not "%~1"=="--no-pause" pause
exit /b %build_result%
