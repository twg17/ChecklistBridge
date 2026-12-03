@echo off
chcp 65001 >nul
title Запуск Веб-сервера чек-листов (ПП 06)

echo ==========================================================
echo    ЗАПУСК АВТОНОМНОГО ВЕБ-СЕРВЕРА ЧЕК-ЛИСТОВ (C#)
echo ==========================================================
echo.
echo Порт: http://localhost:5000
echo.

set SILENT_REG=1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0register_com.ps1" >nul 2>&1

netstat -ano | findstr /r /c:":5000 .*LISTENING" >nul 2>&1
if errorlevel 1 (
    cd /d "%~dp0Web_Server"
    start "" "ChecklistBridge.Web.exe" --setup
    echo Ожидание настройки и запуска веб-службы...
    for /l %%i in (1,1,60) do (
        netstat -ano | findstr /r /c:":5000 .*LISTENING" >nul 2>&1 && goto :web_ready
        ping 127.0.0.1 -n 2 >nul
    )
) else (
    echo [OK] Веб-сервер уже запущен.
    echo Открытие веб-интерфейса в браузере...
    start http://localhost:5000/
)
:web_ready

cd /d "%~dp0"

echo.
echo [OK] Веб-сервер активен.
echo      Если 1С установлена - данные синхронизируются с 1С.
echo      Если 1С не установлена - доступен демо-режим со всеми схемами.
echo.
ping 127.0.0.1 -n 4 >nul
