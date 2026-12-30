@echo off
rem Uses the C# compiler that ships with Windows; nothing to install.
setlocal enabledelayedexpansion
cd /d "%~dp0"
set F=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set IMG=
for %%i in (src\img\*.png) do set IMG=!IMG! /resource:%%i,%%~nxi
"%F%\csc.exe" /nologo /codepage:65001 /optimize+ /target:winexe /platform:x64 /out:X3Pro.exe /main:X3Pro.App /win32icon:src\img\icon.ico /resource:src\MainWindow.xaml,MainWindow.xaml %IMG% ^
 /r:"%F%\WPF\PresentationFramework.dll" /r:"%F%\WPF\PresentationCore.dll" /r:"%F%\WPF\WindowsBase.dll" /r:"%F%\System.Xaml.dll" src\*.cs
