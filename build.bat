@echo off
setlocal
rem Builds net48 LiveAlbum with the .NET SDK. The SDK is a build-time tool only;
rem the published app runs on the .NET Framework 4.8 that ships with Windows.

where dotnet >nul 2>nul
if errorlevel 1 (
  echo [ERROR] 需要 .NET SDK：winget install Microsoft.DotNet.SDK.7
  exit /b 1
)

if not exist "%~dp0dist" mkdir "%~dp0dist"

dotnet build "%~dp0src\LiveAlbum.csproj" -c Release -o "%~dp0dist" ^
  -p:DebugType=none -p:GenerateDocumentationFile=false
if errorlevel 1 (
  echo [ERROR] 编译失败
  exit /b 1
)

if exist "%~dp0tools\ffmpeg.exe" (
  copy /y "%~dp0tools\ffmpeg.exe" "%~dp0dist\ffmpeg.exe" >nul
) else (
  echo [WARN] tools\ffmpeg.exe 缺失，实况与动图将无法播放
)

if exist "%~dp0assets\logo-256.png" copy /y "%~dp0assets\logo-256.png" "%~dp0dist\logo-256.png" >nul
if exist "%~dp0README.txt" copy /y "%~dp0README.txt" "%~dp0dist\使用说明.txt" >nul

echo [OK] dist\LiveAlbum.exe
endlocal