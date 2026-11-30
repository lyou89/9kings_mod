@echo off
setlocal
if /I "%~1"=="copy_dll" (
  dotnet msbuild "%~dp0NineKings.csproj" -t:copy_dll -p:Configuration=Debug -nologo -v:m
  exit /b %ERRORLEVEL%
)
if /I "%~1"=="copy_patcher" (
  dotnet msbuild "%~dp0IMGUIModule.Il2Cpp.CoreCLR.Patcher\IMGUIModule.Il2Cpp.CoreCLR.Patcher.csproj" -t:copy_patcher -p:Configuration=Debug -nologo -v:m
  exit /b %ERRORLEVEL%
)
echo Usage: make copy_dll ^| copy_patcher
exit /b 1
