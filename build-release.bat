@echo off
setlocal
pushd "%~dp0"
if errorlevel 1 exit /b 1

dotnet build HudBreakout.csproj -c Release %*
set "BUILD_EXIT_CODE=%ERRORLEVEL%"

popd
exit /b %BUILD_EXIT_CODE%
