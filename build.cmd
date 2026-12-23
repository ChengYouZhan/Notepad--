@echo off
rem Builds Notepad--.exe and Notepad--Setup.exe with the C# compiler that ships with Windows.
setlocal
cd /d "%~dp0"
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /optimize+ /platform:x64 /codepage:65001 /utf8output /win32icon:src\app.ico /win32manifest:src\app.manifest
if not exist obj\engine.zip call .\pack.cmd
%CSC% /out:obj\Notepad--.exe ^
 /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll ^
 /resource:obj\engine.zip,engine.zip /resource:src\extra.properties,extra.properties src\*.cs || exit /b 1
%CSC% /out:Notepad--Setup.exe /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
 /resource:obj\Notepad--.exe,Notepad--.exe setup\Setup.cs || exit /b 1
copy /y obj\Notepad--.exe Notepad--.exe >nul || echo Notepad--.exe is running; the new version is in obj\ and in Notepad--Setup.exe
