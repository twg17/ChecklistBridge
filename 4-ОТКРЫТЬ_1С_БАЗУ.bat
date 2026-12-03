@echo off
chcp 65001 >nul
title Запуск базы 1С:Предприятие (ПП 06)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0launch_1c.ps1"