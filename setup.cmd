@echo off
rem Installs or updates lilclaude, for you only. No administrator rights, nothing downloaded:
rem it builds the app from the source in this folder with the C# compiler that is part of Windows.
setlocal
title lilclaude setup
set "to=%LOCALAPPDATA%\Programs\lilclaude"

if not exist "%~dp0src\build.rsp" (
  echo Some files are missing. If you opened this from inside the ZIP, extract the whole ZIP first.
  goto failed
)
if not exist "%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" (
  echo lilclaude needs 64-bit Windows 10 or 11.
  goto failed
)

echo Building lilclaude on this PC...
call "%~dp0build.cmd"
if errorlevel 1 (
  echo The build failed, so nothing was installed or changed.
  goto failed
)

rem Updating: close the running copy first. Settings are kept.
if exist "%to%\lilclaude.exe" start "" /wait "%to%\lilclaude.exe" --quit
if not exist "%to%" mkdir "%to%"
copy /y "%~dp0lilclaude.exe" "%to%\" >nul && copy /y "%~dp0uninstall.cmd" "%to%\" >nul
if errorlevel 1 (
  echo Could not write to "%to%". Close lilclaude and try again.
  goto failed
)

rem Adds the Start menu shortcut and the entry in Settings, Apps. Then it opens.
start "" "%to%\lilclaude.exe" --setup
echo Done. lilclaude is open now, and it is in your Start menu from here on.
exit /b 0

:failed
if not "%~1"=="quiet" pause
exit /b 1
