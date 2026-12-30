@echo off
rem Checks the protocol code against simulated mice; no real mouse is touched.
cd /d "%~dp0.."
set F=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%F%\csc.exe" /nologo /codepage:65001 /platform:x64 /out:tests\Tests.exe tests\Tests.cs src\State.cs src\Mouse.cs src\RongYuan.cs src\Xenta.cs src\R6.cs src\Hid.cs src\Actions.cs || exit /b 1
set BAD=0
for %%g in (old new xenta xenta2 r6) do tests\Tests.exe %%g || set BAD=1
exit /b %BAD%
