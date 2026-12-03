[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "   РЕГИСТРАЦИЯ КОМПОНЕНТА 1C (V83.COMConnector)" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host ""

$serverCfgPath = Join-Path $env:ProgramData "ChecklistBridge\config\server-config.json"
$foundDll = $null

if (Test-Path $serverCfgPath) {
    try {
        $cfg = Get-Content $serverCfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($cfg -and $cfg.oneSPlatformPath) {
            $cand = Join-Path $cfg.oneSPlatformPath "comcntr.dll"
            if (Test-Path $cand) { $foundDll = $cand }
            elseif (Test-Path (Join-Path (Join-Path $cfg.oneSPlatformPath "bin") "comcntr.dll")) {
                $foundDll = Join-Path (Join-Path $cfg.oneSPlatformPath "bin") "comcntr.dll"
            }
        }
    } catch {}
}

if (-not $foundDll) {
    foreach ($rp in @(
        "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\1cv8.exe",
        "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\1cv8t.exe"
    )) {
        if (Test-Path $rp) {
            $exePath = (Get-ItemProperty -Path $rp -ErrorAction SilentlyContinue).'(default)'
            if ($exePath) {
                $dll = Join-Path (Split-Path $exePath -Parent) "comcntr.dll"
                if (Test-Path $dll) { $foundDll = $dll; break }
            }
        }
    }
}

if (-not $foundDll) {
    Write-Host "[ОШИБКА] Файл comcntr.dll не найден. Укажите путь к платформе 1С в конфигурации ($serverCfgPath)." -ForegroundColor Red
    if (-not $env:SILENT_REG) { pause }
    exit 1
}

Write-Host "Найден comcntr.dll: $foundDll" -ForegroundColor Green

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if ($isAdmin) {
    $res = Start-Process regsvr32 -ArgumentList "/s `"$foundDll`"" -PassThru -Wait
    if ($res.ExitCode -eq 0) {
        Write-Host "[УСПЕХ] V83.COMConnector зарегистрирован в системе." -ForegroundColor Green
        if (-not $env:SILENT_REG) { pause }
        exit 0
    }
}

try {
    New-Item -Path "HKCU:\Software\Classes\V83.COMConnector" -Value "V83.COMConnector" -Force | Out-Null
    New-Item -Path "HKCU:\Software\Classes\V83.COMConnector\CLSID" -Value "{181E893D-73A4-4722-B61D-D604B3D67D47}" -Force | Out-Null
    $clsidPath = "HKCU:\Software\Classes\CLSID\{181E893D-73A4-4722-B61D-D604B3D67D47}"
    New-Item -Path $clsidPath -Value "V83.COMConnector" -Force | Out-Null
    New-Item -Path "$clsidPath\ProgID" -Value "V83.COMConnector" -Force | Out-Null
    New-Item -Path "$clsidPath\InprocServer32" -Value $foundDll -Force | Out-Null
    Set-ItemProperty -Path "$clsidPath\InprocServer32" -Name "ThreadingModel" -Value "Apartment" | Out-Null
    $testObj = New-Object -ComObject 'V83.COMConnector'
    if ($testObj) {
        [System.Runtime.InteropServices.Marshal]::ReleaseComObject($testObj) | Out-Null
        Write-Host "[УСПЕХ] Библиотека V83.COMConnector зарегистрирована в HKCU." -ForegroundColor Green
        if (-not $env:SILENT_REG) { pause }
        exit 0
    }
} catch {
    Write-Host "[ОШИБКА] Не удалось зарегистрировать V83.COMConnector: $($_.Exception.Message)" -ForegroundColor Red
}

if (-not $env:SILENT_REG) { pause }
exit 1
