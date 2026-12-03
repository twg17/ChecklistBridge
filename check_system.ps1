[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "   ПРОВЕРКА СИСТЕМЫ: Редактор бизнес-процессов (ДЕМО ВЕРСИЯ)" -ForegroundColor Cyan
Write-Host "   Разработчики: Максим, Данил, Григорий" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host ""

$root = $PSScriptRoot
$allOk = $true
$cfgPath = Join-Path $env:ProgramData "ChecklistBridge\config\server-config.json"
$cfg = $null
if (Test-Path $cfgPath) {
    try { $cfg = Get-Content $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json } catch {}
}

function Check-File($fullPath, $desc, $isCritical = $true) {
    if (Test-Path $fullPath) {
        Write-Host "  [OK]   $desc ($fullPath)" -ForegroundColor Green
        return $true
    }
    if ($isCritical) {
        Write-Host "  [FAIL] $desc — НЕ НАЙДЕН ($fullPath)" -ForegroundColor Red
        $script:allOk = $false
    } else {
        Write-Host "  [WARN] $desc — отсутствует ($fullPath)" -ForegroundColor Yellow
    }
    return $false
}

Write-Host "1. Проверка компонентов:" -ForegroundColor Yellow
$null = Check-File (Join-Path $root "Web_Server\ChecklistBridge.Web.exe") "Веб-шлюз и служба" $true
$null = Check-File (Join-Path $root "Web_Server\wwwroot\index.html") "Веб-интерфейс" $true
$null = Check-File (Join-Path $root "WPF_App\ChecklistBridge.Wpf.exe") "Клиент WPF" $true

$ibPath = if ($cfg -and $cfg.oneSInfobasePath) { $cfg.oneSInfobasePath } else { Join-Path $root "1C_Base" }
$null = Check-File (Join-Path $ibPath "1Cv8.1CD") "База 1С" $false

Write-Host ""
Write-Host "2. Проверка конфигурации 1С:" -ForegroundColor Yellow
if ($cfg -and $cfg.oneSPlatformPath) {
    Write-Host "  [OK]   Заданный путь платформы 1С: $($cfg.oneSPlatformPath)" -ForegroundColor Green
} else {
    Write-Host "  [INFO] Путь к платформе 1С пока не задан в $cfgPath." -ForegroundColor Gray
}

Write-Host ""
Write-Host "3. Проверка службы ChecklistBridgeWeb и порта:" -ForegroundColor Yellow
$svc = Get-Service -Name "ChecklistBridgeWeb" -ErrorAction SilentlyContinue
if ($svc) {
    Write-Host "  [OK]   Служба ChecklistBridgeWeb: $($svc.Status)" -ForegroundColor Green
} else {
    Write-Host "  [INFO] Служба ChecklistBridgeWeb не установлена." -ForegroundColor Gray
}

$port = if ($cfg -and $cfg.port) { [int]$cfg.port } else { 5000 }
$portInUse = Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue
if ($portInUse) {
    Write-Host "  [INFO] Порт $port прослушивается." -ForegroundColor Cyan
} else {
    Write-Host "  [OK]   Порт $port свободен." -ForegroundColor Green
}
