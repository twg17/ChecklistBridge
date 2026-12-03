using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ChecklistBridge.Core.Configuration;

namespace ChecklistBridge.Installer.Common;

public sealed class InstallExecutionResult
{
    public int ExitCode { get; init; }
    public bool RebootRequired { get; init; }
    public string SummaryMessage { get; init; } = string.Empty;
    public string LogFilePath { get; init; } = string.Empty;
}

/// <summary>
/// Транзакционный движок установки, обновления, восстановления, изменения и удаления.
/// </summary>
public sealed class PayloadInstallerEngine
{
    private readonly Assembly _hostAssembly;
    private readonly BridgeLogger _logger;
    private readonly List<Action> _rollbackActions = new();

    public PayloadInstallerEngine(Assembly hostAssembly, BridgeLogger logger)
    {
        _hostAssembly = hostAssembly;
        _logger = logger;
    }

    public static bool HasEmbeddedPayload(Assembly hostAssembly) =>
        hostAssembly.GetManifestResourceNames().Any(n => n.EndsWith("payload.zip", StringComparison.OrdinalIgnoreCase));

    public async Task<InstallExecutionResult> ExecuteAsync(
        InstallerOptions opts,
        IProgress<(int Percent, string Step)>? progress,
        CancellationToken cancellationToken)
    {
        if (opts.Mode == InstallerOperationMode.Uninstall)
        {
            return await ExecuteUninstallAsync(opts, progress);
        }

        return await ExecuteInstallOrUpdateAsync(opts, progress, cancellationToken);
    }

    private async Task<InstallExecutionResult> ExecuteInstallOrUpdateAsync(
        InstallerOptions opts,
        IProgress<(int Percent, string Step)>? progress,
        CancellationToken ct)
    {
        bool rebootRequired = false;
        string tempStage = Path.Combine(Path.GetTempPath(), $"ChecklistBridge_Stage_{Guid.NewGuid():N}");
        string? backupDir = null;

        try
        {
            Report(progress, 5, "Проверка прав, места на диске и запущенных процессов...");
            var precheck = SystemRequirementsChecker.Run(opts.InstallDir, opts.PackageKind, opts.WebPort);
            if (!precheck.IsAdmin)
            {
                return Fail(InstallerExitCodes.ElevationRequired, "Для установки требуются права администратора.");
            }
            if (!precheck.Is64BitOs || !precheck.IsSupportedWindowsVersion)
            {
                return Fail(InstallerExitCodes.UnsupportedPlatform, $"Неподдерживаемая ОС: {precheck.OsDescription}. Требуется Windows 10/11 или Server 2019/2022 x64.");
            }
            if (!precheck.HasEnoughDiskSpace)
            {
                return Fail(InstallerExitCodes.InsufficientDiskSpace, $"Недостаточно места на диске: доступно {precheck.FreeSpaceMb} МБ, требуется {precheck.RequiredSpaceMb} МБ.");
            }

            ct.ThrowIfCancellationRequested();

            bool hasPayload = HasEmbeddedPayload(_hostAssembly);
            if (!hasPayload && opts.Mode != InstallerOperationMode.Modify)
            {
                return Fail(InstallerExitCodes.Failed, "Встроенный архив приложения отсутствует. Запустите полный установочный файл.");
            }

            // В режиме Update/Modify сохраняем существующие конфиги и останавливаем службы/процессы
            Report(progress, 12, "Остановка работающих компонентов...");
            WindowsIntegrationHelper.StopTargetProcesses(_logger);
            if (opts.PackageKind == InstallerPackageKind.FullSuite)
            {
                WindowsIntegrationHelper.StopAndDeleteServiceIfExists(_logger);
            }

            long installedBytes = 0;
            if (hasPayload && opts.Mode != InstallerOperationMode.Modify)
            {
                // 1. Установка VC++ Redistributable 2015-2022 x64 (если отсутствует)
                Report(progress, 22, "Проверка и установка Visual C++ Redistributable x64...");
                (bool vcInstalled, _) = SystemRequirementsChecker.CheckVcRedistX64();
                if (!vcInstalled)
                {
                    rebootRequired |= InstallEmbeddedVcRedist(tempStage);
                }
                else
                {
                    _logger.Info("Visual C++ Redistributable x64 уже установлен.");
                }

                ct.ThrowIfCancellationRequested();

                // 2. Резервное копирование при обновлении и распаковка файлов
                if (Directory.Exists(opts.InstallDir) && Directory.EnumerateFileSystemEntries(opts.InstallDir).Any())
                {
                    Report(progress, 34, "Сохранение резервной копии для отката...");
                    backupDir = Path.Combine(Path.GetTempPath(), $"ChecklistBridge_Backup_{Guid.NewGuid():N}");
                    CopyDirectory(opts.InstallDir, backupDir);
                    string capturedBackup = backupDir;
                    string capturedInstall = opts.InstallDir;
                    _rollbackActions.Add(() =>
                    {
                        if (Directory.Exists(capturedBackup))
                        {
                            try
                            {
                                if (Directory.Exists(capturedInstall)) Directory.Delete(capturedInstall, true);
                                CopyDirectory(capturedBackup, capturedInstall);
                            }
                            catch { }
                        }
                    });
                }
                else
                {
                    Directory.CreateDirectory(opts.InstallDir);
                    string capturedInstall = opts.InstallDir;
                    _rollbackActions.Add(() =>
                    {
                        try { if (Directory.Exists(capturedInstall)) Directory.Delete(capturedInstall, true); } catch { }
                    });
                }

                Report(progress, 48, "Распаковка файлов приложения в каталог установки...");
                Directory.CreateDirectory(tempStage);
                ExtractEmbeddedResource("payload.zip", Path.Combine(tempStage, "payload.zip"));
                ZipFile.ExtractToDirectory(Path.Combine(tempStage, "payload.zip"), tempStage, overwriteFiles: true);

                if (opts.InstallWpfClient && Directory.Exists(Path.Combine(tempStage, "WPF_App")))
                {
                    Report(progress, 58, "Копирование клиента WPF...");
                    string dstWpf = Path.Combine(opts.InstallDir, "WPF_App");
                    CopyDirectory(Path.Combine(tempStage, "WPF_App"), dstWpf);
                    installedBytes += GetDirectorySize(dstWpf);
                }

                if (opts.InstallWebService && Directory.Exists(Path.Combine(tempStage, "Web_Server")))
                {
                    Report(progress, 68, "Копирование веб-шлюза и службы...");
                    string dstWeb = Path.Combine(opts.InstallDir, "Web_Server");
                    CopyDirectory(Path.Combine(tempStage, "Web_Server"), dstWeb);
                    installedBytes += GetDirectorySize(dstWeb);
                }

                string demoBaseSrc = Path.Combine(tempStage, "DemoBase");
                if (opts.PackageKind == InstallerPackageKind.FullSuite && Directory.Exists(demoBaseSrc))
                {
                    Report(progress, 74, "Копирование демонстрационной базы 1С...");
                    string dstDemo = Path.Combine(opts.InstallDir, "DemoBase");
                    CopyDirectory(demoBaseSrc, dstDemo);
                    installedBytes += GetDirectorySize(dstDemo);
                }

                string uninstallSrcDir = Path.Combine(tempStage, "Uninstaller");
                if (Directory.Exists(uninstallSrcDir))
                {
                    CopyDirectory(uninstallSrcDir, opts.InstallDir);
                }
            }
            else if (Directory.Exists(opts.InstallDir))
            {
                Report(progress, 55, "Режим изменения параметров: обновление конфигурации...");
                installedBytes = GetDirectorySize(opts.InstallDir);
            }

            string uninstallExeDst = Path.Combine(opts.InstallDir, "ChecklistBridge.Uninstaller.exe");

            ct.ThrowIfCancellationRequested();

            // 3. Сохранение настроек клиента и сервера (с DPAPI-защитой секретов)
            Report(progress, 80, "Сохранение конфигурации и защита секретов (DPAPI)...");
            AppPaths.EnsureProgramDataStructure();
            WindowsIntegrationHelper.EnsureProgramDataPermissions(_logger);

            var userSettings = BridgeConfigStore.LoadClientSettings();
            userSettings.Language = opts.Language;
            userSettings.DataFolder = string.IsNullOrWhiteSpace(opts.UserDataDir) ? AppPaths.LocalUserRoot : opts.UserDataDir;
            userSettings.ServerUrl = $"http://127.0.0.1:{opts.WebPort}";
            userSettings.Username = opts.OneSUsername;
            if (!string.IsNullOrEmpty(opts.OneSPassword))
            {
                userSettings.SetPasswordPlain(opts.OneSPassword);
            }
            userSettings.FirstRunCompleted = true;
            Directory.CreateDirectory(userSettings.DataFolder);
            BridgeConfigStore.SaveClientSettings(userSettings);

            if (opts.PackageKind == InstallerPackageKind.FullSuite)
            {
                var srvCfg = BridgeConfigStore.LoadServerConfig();
                srvCfg.Port = opts.WebPort;
                srvCfg.AllowNetworkAccess = opts.AllowNetworkAccess;
                srvCfg.ListenHost = opts.AllowNetworkAccess ? "0.0.0.0" : "127.0.0.1";
                srvCfg.OneSEnabled = opts.InstallOneSSync;
                srvCfg.OneSPlatformPath = opts.InstallOneSSync ? opts.OneSPlatformPath : string.Empty;
                srvCfg.OneSInfobasePath = opts.InstallOneSSync ? opts.OneSInfobasePath : string.Empty;
                srvCfg.UseDemoInfobase = opts.UseDemoInfobase;
                srvCfg.OneSUsername = opts.OneSUsername;
                if (!string.IsNullOrEmpty(opts.OneSPassword))
                {
                    srvCfg.SetOneSPasswordPlain(opts.OneSPassword);
                }
                srvCfg.DataDirectory = AppPaths.DataDir;
                BridgeConfigStore.SaveServerConfig(srvCfg);

                if (opts.InstallOneSSync && !string.IsNullOrWhiteSpace(opts.OneSPlatformPath))
                {
                    WindowsIntegrationHelper.RegisterComConnectorIfValid(opts.OneSPlatformPath, _logger);
                }
            }

            // 4. Служба Windows и брандмауэр (только при установке веб-части)
            if (opts.PackageKind == InstallerPackageKind.FullSuite && opts.InstallWebService)
            {
                Report(progress, 88, "Установка и запуск службы Windows ChecklistBridgeWeb...");
                string webExe = Path.Combine(opts.InstallDir, "Web_Server", "ChecklistBridge.Web.exe");
                WindowsIntegrationHelper.InstallAndStartWebService(webExe, _logger);
                _rollbackActions.Add(() => WindowsIntegrationHelper.StopAndDeleteServiceIfExists(_logger));

                WindowsIntegrationHelper.ConfigureFirewallRule(opts.WebPort, opts.AllowNetworkAccess, _logger);
                if (opts.AllowNetworkAccess)
                {
                    _rollbackActions.Add(() => WindowsIntegrationHelper.RemoveFirewallRule(_logger));
                }

                Report(progress, 93, "Проверка /health веб-службы...");
                (bool healthOk, string healthMsg) = await WindowsIntegrationHelper.CheckWebHealthAsync(opts.WebPort);
                if (!healthOk)
                {
                    throw new InvalidOperationException(healthMsg);
                }
                _logger.Info(healthMsg);
            }

            // 5. Ярлыки и запись в реестр "Установка и удаление программ"
            Report(progress, 96, "Создание ярлыков и регистрация в Windows...");
            CreateApplicationShortcuts(opts, uninstallExeDst);
            WindowsIntegrationHelper.WriteUninstallRegistryEntry(opts, uninstallExeDst, installedBytes / 1024);
            _rollbackActions.Add(() => WindowsIntegrationHelper.RemoveUninstallRegistryEntry(opts.PackageKind));

            SaveInstallManifest(opts);
            Report(progress, 100, "Установка успешно завершена.");

            return new InstallExecutionResult
            {
                ExitCode = rebootRequired ? InstallerExitCodes.RebootRequired : InstallerExitCodes.Success,
                RebootRequired = rebootRequired,
                LogFilePath = _logger.LogFilePath,
                SummaryMessage = rebootRequired
                    ? "Установка завершена, но для завершения настройки компонентов Visual C++ рекомендуется перезагрузить компьютер."
                    : "Установка успешно завершена."
            };
        }
        catch (OperationCanceledException)
        {
            _logger.Warn("Установка отменена пользователем. Выполняется откат изменений...");
            Rollback();
            return new InstallExecutionResult
            {
                ExitCode = InstallerExitCodes.CancelledByUser,
                LogFilePath = _logger.LogFilePath,
                SummaryMessage = "Установка отменена пользователем. Изменения откачены."
            };
        }
        catch (Exception ex)
        {
            _logger.Error("Ошибка во время установки. Выполняется откат изменений...", ex);
            Rollback();
            return Fail(InstallerExitCodes.Failed, $"Установка прервана из-за ошибки: {ex.Message}\nПодробности в журнале: {_logger.LogFilePath}");
        }
        finally
        {
            try { if (Directory.Exists(tempStage)) Directory.Delete(tempStage, true); } catch { }
            try { if (backupDir != null && Directory.Exists(backupDir)) Directory.Delete(backupDir, true); } catch { }
        }
    }

    private Task<InstallExecutionResult> ExecuteUninstallAsync(
        InstallerOptions opts,
        IProgress<(int Percent, string Step)>? progress)
    {
        try
        {
            Report(progress, 15, "Остановка работающих приложений и службы...");
            WindowsIntegrationHelper.StopTargetProcesses(_logger);

            if (opts.PackageKind == InstallerPackageKind.FullSuite)
            {
                Report(progress, 35, "Удаление службы Windows и правил брандмауэра...");
                WindowsIntegrationHelper.StopAndDeleteServiceIfExists(_logger);
                WindowsIntegrationHelper.RemoveFirewallRule(_logger);
            }

            Report(progress, 60, "Удаление ярлыков и записей реестра...");
            RemoveApplicationShortcuts();
            WindowsIntegrationHelper.RemoveUninstallRegistryEntry(opts.PackageKind);

            Report(progress, 85, "Удаление файлов программы...");
            string currentExe = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            string currentDir = Path.GetDirectoryName(currentExe) ?? string.Empty;
            bool selfHostedInInstallDir = !string.IsNullOrEmpty(opts.InstallDir) &&
                Path.GetFullPath(currentDir).TrimEnd('\\').Equals(Path.GetFullPath(opts.InstallDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

            if (Directory.Exists(opts.InstallDir))
            {
                if (!selfHostedInInstallDir)
                {
                    Directory.Delete(opts.InstallDir, true);
                }
                else
                {
                    foreach (string subDir in Directory.GetDirectories(opts.InstallDir))
                    {
                        try { Directory.Delete(subDir, true); } catch { }
                    }
                    ScheduleSelfDirectoryCleanup(opts.InstallDir);
                }
            }

            Report(progress, 100, "Удаление завершено.");
            _logger.Info("Деинсталляция успешно завершена.");

            return Task.FromResult(new InstallExecutionResult
            {
                ExitCode = InstallerExitCodes.Success,
                LogFilePath = _logger.LogFilePath,
                SummaryMessage = "Удаление всех выбранных компонентов успешно завершено."
            });
        }
        catch (Exception ex)
        {
            _logger.Error("Ошибка при удалении", ex);
            return Task.FromResult(Fail(InstallerExitCodes.Failed, $"Ошибка при удалении: {ex.Message}"));
        }
    }

    private bool InstallEmbeddedVcRedist(string tempStage)
    {
        Directory.CreateDirectory(tempStage);
        string vcExe = Path.Combine(tempStage, "vc_redist.x64.exe");
        if (!TryExtractEmbeddedResource("vc_redist.x64.exe", vcExe))
        {
            _logger.Warn("Встроенный пакет vc_redist.x64.exe не найден, пропускаем.");
            return false;
        }

        _logger.Info("Запуск установки Visual C++ Redistributable 2015–2022 x64...");
        int code = WindowsIntegrationHelper.RunCommand(vcExe, "/install /quiet /norestart", out string output);
        _logger.Info($"vc_redist.x64.exe завершился с кодом {code}. {output}");

        if (code == 3010) return true;
        if (code == 0 || code == 1638) return false;
        throw new InvalidOperationException($"Установка Visual C++ Redistributable x64 завершилась с кодом {code}.");
    }

    private void CreateApplicationShortcuts(InstallerOptions opts, string uninstallerExe)
    {
        string startFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            AppBranding.ProductName);
        Directory.CreateDirectory(startFolder);

        string wpfExe = Path.Combine(opts.InstallDir, "WPF_App", "ChecklistBridge.Wpf.exe");
        string kindArg = opts.PackageKind == InstallerPackageKind.ClientOnly ? "client" : "full";

        if (opts.CreateStartMenuShortcuts)
        {
            if (opts.InstallWpfClient && File.Exists(wpfExe))
            {
                WindowsIntegrationHelper.CreateShortcut(
                    Path.Combine(startFolder, $"{AppBranding.ProductName} ({AppBranding.DemoLabel}).lnk"),
                    wpfExe, "", Path.GetDirectoryName(wpfExe)!,
                    $"{AppBranding.ProductName} ({AppBranding.DemoLabel}). {AppBranding.Copyright}",
                    wpfExe);

                WindowsIntegrationHelper.CreateShortcut(
                    Path.Combine(startFolder, "Настройки подключения.lnk"),
                    wpfExe, "--settings", Path.GetDirectoryName(wpfExe)!,
                    $"Настройки подключения — {AppBranding.ProductName}",
                    wpfExe);
            }

            if (opts.PackageKind == InstallerPackageKind.FullSuite && opts.InstallWebService)
            {
                string webUrlFile = Path.Combine(startFolder, "Веб-панель (браузер).url");
                File.WriteAllText(webUrlFile, $"[InternetShortcut]\r\nURL=http://127.0.0.1:{opts.WebPort}/\r\n");
            }

            if (File.Exists(uninstallerExe))
            {
                WindowsIntegrationHelper.CreateShortcut(
                    Path.Combine(startFolder, $"Удалить {AppBranding.ProductName}.lnk"),
                    uninstallerExe, $"/MODE=uninstall /KIND={kindArg}", opts.InstallDir,
                    $"Удаление {AppBranding.ProductName}",
                    uninstallerExe);
            }
        }

        if (opts.CreateDesktopShortcut && opts.InstallWpfClient && File.Exists(wpfExe))
        {
            string desktopLink = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                $"{AppBranding.ProductName} ({AppBranding.DemoLabel}).lnk");
            WindowsIntegrationHelper.CreateShortcut(
                desktopLink, wpfExe, "", Path.GetDirectoryName(wpfExe)!,
                $"{AppBranding.ProductName} ({AppBranding.DemoLabel}). {AppBranding.Copyright}",
                wpfExe);
        }
    }

    private static void RemoveApplicationShortcuts()
    {
        try
        {
            string startFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                AppBranding.ProductName);
            if (Directory.Exists(startFolder)) Directory.Delete(startFolder, true);
        }
        catch { }

        try
        {
            string desktopLink = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                $"{AppBranding.ProductName} ({AppBranding.DemoLabel}).lnk");
            if (File.Exists(desktopLink)) File.Delete(desktopLink);
        }
        catch { }
    }

    private static void SaveInstallManifest(InstallerOptions opts)
    {
        AppPaths.EnsureProgramDataStructure();
        string manifestPath = Path.Combine(AppPaths.ConfigDir, "install-manifest.json");
        var payload = new
        {
            packageKind = opts.PackageKind.ToString(),
            installDir = opts.InstallDir,
            version = AppBranding.ProductVersion,
            installedAtUtc = DateTime.UtcNow,
            webPort = opts.WebPort,
            installWpfClient = opts.InstallWpfClient,
            installWebService = opts.InstallWebService,
            installOneSSync = opts.InstallOneSSync
        };
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void ScheduleSelfDirectoryCleanup(string dir)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"{dir}\"",
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
        catch { }
    }

    private void Rollback()
    {
        for (int i = _rollbackActions.Count - 1; i >= 0; i--)
        {
            try { _rollbackActions[i](); } catch { }
        }
        _rollbackActions.Clear();
    }

    private void ExtractEmbeddedResource(string suffix, string destPath)
    {
        if (!TryExtractEmbeddedResource(suffix, destPath))
            throw new FileNotFoundException($"Встроенный ресурс '{suffix}' не найден в пакете установщика.");
    }

    private bool TryExtractEmbeddedResource(string suffix, string destPath)
    {
        string? resName = _hostAssembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        if (resName == null) return false;

        using Stream src = _hostAssembly.GetManifestResourceStream(resName)!;
        using FileStream dst = File.Create(destPath);
        src.CopyTo(dst);
        return true;
    }

    private static void CopyDirectory(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (string file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
        }
        foreach (string sub in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(sub, Path.Combine(targetDir, Path.GetFileName(sub)));
        }
    }

    private static long GetDirectorySize(string dir) =>
        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);

    private InstallExecutionResult Fail(int exitCode, string message)
    {
        _logger.Error(message);
        return new InstallExecutionResult
        {
            ExitCode = exitCode,
            LogFilePath = _logger.LogFilePath,
            SummaryMessage = message
        };
    }

    private static void Report(IProgress<(int Percent, string Step)>? progress, int pct, string text) =>
        progress?.Report((pct, text));
}
