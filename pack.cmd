@echo off
rem Packs third_party\scintilla-5.7.0 into obj\engine.zip (embedded in the exe).
cd /d "%~dp0"
if not exist obj mkdir obj
powershell -NoProfile -Command "Compress-Archive -Force -Path third_party\scintilla-5.7.0\* -DestinationPath obj\engine.zip"
