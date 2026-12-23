@echo off
rem Builds lilclaude.exe with the C# compiler that is part of Windows. Nothing is downloaded.
rem "build tests" builds tests\Tests.exe instead.
setlocal
pushd "%~dp0"
set "fw=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
set "refs=/lib:"%fw%","%fw%\WPF","%WINDIR%\System32\WinMetadata""
if /i "%~1"=="tests" (
  "%fw%\csc.exe" %refs% /target:exe /main:LilClaude.Tests /out:tests\Tests.exe @src\build.rsp tests\Tests.cs tests\Bench.cs
) else (
  "%fw%\csc.exe" %refs% /target:winexe /main:LilClaude.Program /out:lilclaude.exe @src\build.rsp
)
set "result=%errorlevel%"
popd
exit /b %result%
