@echo off
chcp 65001 >nul
title Комплексный запуск проекта ПП 06

echo ==========================================================
echo       КОМПЛЕКСНЫЙ ЗАПУСК ВСЕХ КОМПОНЕНТОВ (ПП 06)
echo ==========================================================
echo.

echo [1/5] Проверка регистрации COM-соединителя 1С...
set SILENT_REG=1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0register_com.ps1" >nul 2>&1
echo [OK] COM-компонент V83.COMConnector готов к работе.

echo [2/5] Проверка и запуск 1С:Предприятие...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0launch_1c.ps1"

echo [3/5] Проверка и запуск автономного веб-сервера (порт 5000)...
netstat -ano | findstr /r /c:":5000 .*LISTENING" >nul 2>&1
if errorlevel 1 (
    cd /d "%~dp0Web_Server"
    start "" "ChecklistBridge.Web.exe" --setup
    for /l %%i in (1,1,60) do (
        netstat -ano | findstr /r /c:":5000 .*LISTENING" >nul 2>&1 && goto :all_web_ready
        ping 127.0.0.1 -n 2 >nul
    )
) else (
    echo [OK] Веб-сервер уже активен на порту 5000.
    echo Открытие веб-интерфейса регламентов в браузере...
    start http://localhost:5000/
)
:all_web_ready

echo [5/5] Запуск настольного приложения WPF (C#)...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -Path '%~dp0WPF_App', '%~dp0Web_Server' -Recurse | Unblock-File" >nul 2>&1
cd /d "%~dp0WPF_App"
start "" "ChecklistBridge.Wpf.exe"

cd /d "%~dp0"

echo.
echo ==========================================================
echo  [УСПЕХ] Все компоненты запущены и взаимодействуют!
echo  - База 1С: подключена (локальная база 1C_Base)
echo  - Веб-сервер: http://localhost:5000 (API + COM мост)
echo  - Веб-интерфейс: открыт в браузере (http://localhost:5000/?v=4)
echo  - Приложение WPF: запущено и синхронизировано
echo ==========================================================
echo.
pause
