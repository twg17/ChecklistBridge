@echo off
chcp 65001 >nul
title Запуск настольного приложения WPF (ПП 06)

echo ==========================================================
echo    ЗАПУСК НАСТОЛЬНОГО ПРИЛОЖЕНИЯ (WPF C#)
echo ==========================================================
echo.

powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -Path '%~dp0WPF_App', '%~dp0Web_Server' -Recurse | Unblock-File" >nul 2>&1

set SILENT_REG=1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0register_com.ps1" >nul 2>&1

netstat -ano | findstr /r /c:":5000 .*LISTENING" >nul 2>&1
if errorlevel 1 (
    echo [INFO] Веб-сервер не был запущен. Запускаем фоновый сервис...
    cd /d "%~dp0Web_Server"
    start "" /min "ChecklistBridge.Web.exe" --no-setup
    ping 127.0.0.1 -n 3 >nul
)

echo Запуск окна приложения WPF...
cd /d "%~dp0WPF_App"
start "" "ChecklistBridge.Wpf.exe"

cd /d "%~dp0"

echo.
echo [OK] Приложение запущено.
ping 127.0.0.1 -n 3 >nul
