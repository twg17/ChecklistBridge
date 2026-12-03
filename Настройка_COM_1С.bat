@echo off
chcp 65001 >nul
title Регистрация V83.COMConnector 1С
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0register_com.ps1"