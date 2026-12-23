@echo off
rem Usage: tests\run.cmd [temp folder]
setlocal
cd /d "%~dp0.."
set "OUT=%~1"
if "%OUT%"=="" set "OUT=%TEMP%\NotepadMM-tests"
if not exist "%OUT%" mkdir "%OUT%"
if not exist obj\engine.zip call .\pack.cmd
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:exe /platform:x64 /codepage:65001 /utf8output /main:NotepadMM.Tests ^
 /out:"%OUT%\tests.exe" /win32manifest:src\app.manifest ^
 /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll ^
 /resource:obj\engine.zip,engine.zip /resource:src\extra.properties,extra.properties src\*.cs tests\Tests.cs || exit /b 1
"%OUT%\tests.exe" "%OUT%" "%CD%"
