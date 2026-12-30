@echo off
title SmartParking - Tao icon
rem Dat icon SmartParking len Desktop va don shortcut cua ban cu.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\shortcuts.ps1
pause
