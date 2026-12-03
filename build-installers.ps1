[CmdletBinding()]
param(
    [switch]$SkipBaseCopy
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$root = $PSScriptRoot
$slnRoot = Join-Path $root "src_temp\ChecklistBridge"
$propsPath = Join-Path $slnRoot "Directory.Build.props"
[xml]$propsXml = Get-Content $propsPath -Encoding UTF8
$versionPrefix = ($propsXml.Project.PropertyGroup.VersionPrefix | Select-Object -First 1).Trim()
$assemblyVersion = ($propsXml.Project.PropertyGroup.AssemblyVersion | Select-Object -First 1).Trim()
if (-not $assemblyVersion) { $assemblyVersion = "$versionPrefix.0" }

Write-Host "========================================================================" -ForegroundColor Cyan
Write-Host " Редактор бизнес-процессов (ДЕМО ВЕРСИЯ) — Сборка установщиков v$assemblyVersion" -ForegroundColor Cyan
Write-Host " Разработчики: Максим, Данил, Григорий" -ForegroundColor Cyan
Write-Host "========================================================================" -ForegroundColor Cyan

# Останавливаем работающие процессы проекта, чтобы избежать блокировки файлов
Get-Process ChecklistBridge* -ErrorAction SilentlyContinue | Stop-Process -Force

$stageRoot = Join-Path $slnRoot "_stage_build"
$payloadsRoot = Join-Path $slnRoot "payloads"
$distDir = Join-Path $root "dist"

foreach ($d in @($stageRoot, $payloadsRoot)) {
    if (Test-Path $d) { Remove-Item $d -Recurse -Force }
}
New-Item -ItemType Directory -Path $stageRoot, (Join-Path $payloadsRoot "client"), (Join-Path $payloadsRoot "full"), $distDir -Force | Out-Null

$vcRedistPath = Join-Path $slnRoot "Assets\redist\vc_redist.x64.exe"
if (-not (Test-Path $vcRedistPath)) {
    throw "Не найден файл vc_redist.x64.exe в $vcRedistPath"
}

Write-Host "`n[1/5] Публикация ChecklistBridge.Wpf (self-contained win-x64)..." -ForegroundColor Yellow
$wpfStage = Join-Path $stageRoot "WPF_App"
dotnet publish (Join-Path $slnRoot "ChecklistBridge.Wpf\ChecklistBridge.Wpf.csproj") -c Release -r win-x64 --self-contained true -o $wpfStage
if ($LASTEXITCODE -ne 0) { throw "Ошибка публикации ChecklistBridge.Wpf" }

# Синхронизируем рабочую папку WPF_App в корне дистрибутива
$wpfLive = Join-Path $root "WPF_App"
if (Test-Path $wpfLive) { Remove-Item $wpfLive -Recurse -Force }
Copy-Item $wpfStage $wpfLive -Recurse -Force

Write-Host "`n[2/5] Публикация ChecklistBridge.Web (self-contained win-x64)..." -ForegroundColor Yellow
$webStage = Join-Path $stageRoot "Web_Server"
dotnet publish (Join-Path $slnRoot "ChecklistBridge.Web\ChecklistBridge.Web.csproj") -c Release -r win-x64 --self-contained true -o $webStage
if ($LASTEXITCODE -ne 0) { throw "Ошибка публикации ChecklistBridge.Web" }

# Копируем офлайн wwwroot в stage-каталог и обновляем рабочую папку Web_Server
$liveWww = Join-Path $root "Web_Server\wwwroot"
$stageWww = Join-Path $webStage "wwwroot"
if (Test-Path $stageWww) { Remove-Item $stageWww -Recurse -Force }
Copy-Item $liveWww $stageWww -Recurse -Force

$webLive = Join-Path $root "Web_Server"
Get-ChildItem $webStage | Where-Object { $_.Name -ne "wwwroot" -and $_.Name -ne "data" } | ForEach-Object {
    Copy-Item $_.FullName $webLive -Recurse -Force
}

Write-Host "`n[3/5] Публикация ChecklistBridge.Uninstaller..." -ForegroundColor Yellow
$uninstStage = Join-Path $stageRoot "Uninstaller"
dotnet publish (Join-Path $slnRoot "ChecklistBridge.Uninstaller\ChecklistBridge.Uninstaller.csproj") -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $uninstStage
if ($LASTEXITCODE -ne 0) { throw "Ошибка публикации ChecklistBridge.Uninstaller" }

Write-Host "`n[4/5] Формирование payload.zip для клиентского и полного установщиков..." -ForegroundColor Yellow
Add-Type -AssemblyName System.IO.Compression.FileSystem

# Payload 1: Клиент (WPF)
$clientTree = Join-Path $stageRoot "tree_client"
New-Item -ItemType Directory -Path (Join-Path $clientTree "WPF_App"), (Join-Path $clientTree "Uninstaller") -Force | Out-Null
Copy-Item "$wpfStage\*" (Join-Path $clientTree "WPF_App") -Recurse -Force
Copy-Item (Join-Path $uninstStage "ChecklistBridge.Uninstaller.exe") (Join-Path $clientTree "Uninstaller\") -Force
$clientPayloadZip = Join-Path $payloadsRoot "client\payload.zip"
[System.IO.Compression.ZipFile]::CreateFromDirectory($clientTree, $clientPayloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

# Payload 2: Полная установка (WPF + Веб-служба + Демо-база 1С + Деинсталлятор)
$fullTree = Join-Path $stageRoot "tree_full"
New-Item -ItemType Directory -Path (Join-Path $fullTree "WPF_App"), (Join-Path $fullTree "Web_Server"), (Join-Path $fullTree "Uninstaller") -Force | Out-Null
Copy-Item "$wpfStage\*" (Join-Path $fullTree "WPF_App") -Recurse -Force
Copy-Item "$webStage\*" (Join-Path $fullTree "Web_Server") -Recurse -Force
Copy-Item (Join-Path $uninstStage "ChecklistBridge.Uninstaller.exe") (Join-Path $fullTree "Uninstaller\") -Force

$demoBaseSrc = Join-Path $root "1C_Base"
if (-not $SkipBaseCopy -and (Test-Path (Join-Path $demoBaseSrc "1Cv8.1CD"))) {
    $demoBaseDst = Join-Path $fullTree "DemoBase"
    New-Item -ItemType Directory -Path $demoBaseDst -Force | Out-Null
    Copy-Item "$demoBaseSrc\*" $demoBaseDst -Recurse -Force
}

$fullPayloadZip = Join-Path $payloadsRoot "full\payload.zip"
[System.IO.Compression.ZipFile]::CreateFromDirectory($fullTree, $fullPayloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host "`n[5/5] Сборка самодостаточных однофайловых установщиков..." -ForegroundColor Yellow
$setupClientDir = Join-Path $stageRoot "out_client"
dotnet publish (Join-Path $slnRoot "ChecklistBridge.Installer.Client\ChecklistBridge.Installer.Client.csproj") -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $setupClientDir
if ($LASTEXITCODE -ne 0) { throw "Ошибка сборки установщика клиента" }

$setupFullDir = Join-Path $stageRoot "out_full"
dotnet publish (Join-Path $slnRoot "ChecklistBridge.Installer.Full\ChecklistBridge.Installer.Full.csproj") -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $setupFullDir
if ($LASTEXITCODE -ne 0) { throw "Ошибка сборки полного установщика" }

$clientOutExe = Join-Path $distDir "ChecklistBridge-Setup-Client-$assemblyVersion-Demo.exe"
$fullOutExe = Join-Path $distDir "ChecklistBridge-Setup-Full-$assemblyVersion-Demo.exe"
Copy-Item (Join-Path $setupClientDir "ChecklistBridge.Installer.Client.exe") $clientOutExe -Force
Copy-Item (Join-Path $setupFullDir "ChecklistBridge.Installer.Full.exe") $fullOutExe -Force

# Опциональная цифровая подпись через переменные окружения SIGN_PFX_PATH и SIGN_PFX_PASSWORD
if ($env:SIGN_PFX_PATH -and (Test-Path $env:SIGN_PFX_PATH)) {
    $signtool = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($signtool) {
        $tsUrl = if ($env:SIGN_TIMESTAMP_URL) { $env:SIGN_TIMESTAMP_URL } else { "http://timestamp.digicert.com" }
        foreach ($exe in @($clientOutExe, $fullOutExe)) {
            $signArgs = @("sign", "/fd", "SHA256", "/tr", $tsUrl, "/td", "SHA256", "/f", $env:SIGN_PFX_PATH)
            if ($env:SIGN_PFX_PASSWORD) { $signArgs += @("/p", $env:SIGN_PFX_PASSWORD) }
            $signArgs += $exe
            & $signtool.Path @signArgs
            if ($LASTEXITCODE -ne 0) { throw "Ошибка цифровой подписи $exe" }
        }
        Write-Host "[OK] Установщики подписаны электронной подписью." -ForegroundColor Green
    } else {
        Write-Host "[ИНФО] SIGN_PFX_PATH задан, но signtool.exe не найден в PATH — подпись пропущена." -ForegroundColor Yellow
    }
} else {
    Write-Host "[ИНФО] Сертификат не задан (SIGN_PFX_PATH пуст) — собраны неподписанные демо-установщики." -ForegroundColor Gray
}

# Удаляем временные сборочные каталоги
Remove-Item $stageRoot -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $payloadsRoot -Recurse -Force -ErrorAction SilentlyContinue

Write-Host "`n========================================================================" -ForegroundColor Green
Write-Host " ГОТОВО!" -ForegroundColor Green
Write-Host " 1. Клиент (WPF):      $clientOutExe ($([math]::Round((Get-Item $clientOutExe).Length / 1MB, 1)) МБ)"
Write-Host " 2. Полная установка:  $fullOutExe ($([math]::Round((Get-Item $fullOutExe).Length / 1MB, 1)) МБ)"
Write-Host "========================================================================" -ForegroundColor Green
