[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$serverCfgPath = Join-Path $env:ProgramData "ChecklistBridge\config\server-config.json"
$cfg = $null
if (Test-Path $serverCfgPath) {
    try { $cfg = Get-Content $serverCfgPath -Raw -Encoding UTF8 | ConvertFrom-Json } catch {}
}

$ibPath = if ($cfg -and $cfg.oneSInfobasePath -and (Test-Path (Join-Path $cfg.oneSInfobasePath "1Cv8.1CD"))) {
    $cfg.oneSInfobasePath
} else {
    Join-Path $PSScriptRoot "1C_Base"
}

if (-not (Test-Path (Join-Path $ibPath "1Cv8.1CD"))) {
    Write-Host "[ОШИБКА] Информационная база 1С не найдена: $ibPath" -ForegroundColor Red
    Write-Host "Укажите расположение базы через настройки приложения или режим 'Изменить' установщика." -ForegroundColor Yellow
    exit 1
}

$running = Get-Process | Where-Object { $_.ProcessName -match "^1cv8|^1cestart" } | Select-Object -First 1
if ($running) {
    Write-Host "[OK] Сеанс 1С:Предприятие уже запущен ($($running.ProcessName), PID: $($running.Id))." -ForegroundColor Green
    exit 0
}

function Find-1CExecutableFromConfigOrRegistry {
    if ($cfg -and $cfg.oneSPlatformPath -and (Test-Path $cfg.oneSPlatformPath)) {
        foreach ($name in @("1cv8.exe", "1cv8t.exe", "1cv8c.exe")) {
            $cand = Join-Path $cfg.oneSPlatformPath $name
            if (Test-Path $cand) { return $cand }
            $binCand = Join-Path (Join-Path $cfg.oneSPlatformPath "bin") $name
            if (Test-Path $binCand) { return $binCand }
        }
    }

    $regPaths = @(
        "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\1cv8.exe",
        "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\1cv8t.exe",
        "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\1cestart.exe",
        "HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\1cv8.exe",
        "HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\1cv8t.exe"
    )
    foreach ($rp in $regPaths) {
        if (Test-Path $rp) {
            $val = (Get-ItemProperty -Path $rp -ErrorAction SilentlyContinue).'(default)'
            if ($val -and (Test-Path $val)) { return $val }
        }
    }
    return $null
}

$foundExe = Find-1CExecutableFromConfigOrRegistry
if (-not $foundExe) {
    Write-Host "[ИНФО] Платформа 1С не задана в конфигурации ($serverCfgPath)." -ForegroundColor Yellow
    Write-Host "       Задайте путь к 1С в мастере установки или в настройках приложения." -ForegroundColor Gray
    exit 0
}

Write-Host "Запуск 1С:Предприятие: $foundExe" -ForegroundColor Green
Write-Host "База: $ibPath" -ForegroundColor Green

$argsList = "ENTERPRISE /F `"$ibPath`""
if ($cfg -and -not [string]::IsNullOrWhiteSpace($cfg.oneSUsername)) {
    $argsList += " /N `"$($cfg.oneSUsername)`""
}

Start-Process -FilePath $foundExe -ArgumentList $argsList
Write-Host "[OK] Сеанс 1С запускается..." -ForegroundColor Green
Start-Sleep -Seconds 2
exit 0
