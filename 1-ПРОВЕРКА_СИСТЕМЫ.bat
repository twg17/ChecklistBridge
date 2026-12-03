@echo off
chcp 65001 >nul
title Проверка готовности проекта ПП 06
cls
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0check_system.ps1"
echo.
pause