@echo off
title WindowKitty
cd /d "%TEMP%" & powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0src\WindowKitty.ps1" -Uninstall & pause & exit
