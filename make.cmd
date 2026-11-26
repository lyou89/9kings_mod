@echo off
setlocal
if /I "%~1"=="copy_dll" (
  dotnet msbuild "%~dp0NineKings.csproj" -t:copy_dll -p:Configuration=Debug -nologo -v:m
  exit /b %ERRORLEVEL%
)
echo Usage: make copy_dll
exit /b 1
