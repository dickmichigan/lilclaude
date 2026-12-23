@echo off
rem Removes what setup.cmd added, and nothing else. Your Claude chats are never touched.
setlocal
set "to=%LOCALAPPDATA%\Programs\lilclaude"
if exist "%to%\lilclaude.exe" start "" /wait "%to%\lilclaude.exe" --quit
for %%f in (lilclaude.exe settings.json error.log) do if exist "%to%\%%f" del "%to%\%%f"
if exist "%APPDATA%\Microsoft\Windows\Start Menu\Programs\lilclaude.lnk" del "%APPDATA%\Microsoft\Windows\Start Menu\Programs\lilclaude.lnk"
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\lilclaude" /f >nul 2>&1
if exist "%to%\lilclaude.exe" (echo Could not remove lilclaude.exe. Close it and try again.& pause & exit /b 1)
echo lilclaude has been removed.
rem This file may be in that folder too, so it goes last ("goto" lets go of it first).
rem The folder stays if you put something else in it.
(goto) 2>nul & cd /d "%TEMP%" & (if exist "%to%\uninstall.cmd" del "%to%\uninstall.cmd") & rmdir "%to%" 2>nul
