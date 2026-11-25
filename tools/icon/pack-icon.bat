@echo off
setlocal
if not exist "%~dp0..\..\assets\logo-source.png" (
  echo [SKIP] 未找到 assets\logo-source.png
  exit /b 0
)
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
"%CSC%" /nologo /target:exe /out:"%~dp0PackIcon.exe" /r:System.Drawing.dll "%~dp0PackIcon.cs"
if errorlevel 1 exit /b 1
"%~dp0PackIcon.exe" "%~dp0..\..\assets\logo-source.png" "%~dp0..\..\assets\app.ico" "%~dp0..\..\assets\logo-256.png"
