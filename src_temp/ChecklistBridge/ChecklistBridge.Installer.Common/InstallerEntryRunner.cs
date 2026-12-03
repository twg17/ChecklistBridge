using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using ChecklistBridge.Core.Configuration;

namespace ChecklistBridge.Installer.Common;

/// <summary>
/// Единая точка запуска мастера установки, тихого режима и защиты от повторного старта.
/// </summary>
public static class InstallerEntryRunner
{
    public static int Run(Application app, Assembly hostAssembly, InstallerPackageKind defaultKind, string[] args)
    {
        var opts = InstallerOptions.Parse(args, defaultKind);
        foreach (string a in args)
        {
            if (a.Equals("/KIND=client", StringComparison.OrdinalIgnoreCase)) opts.PackageKind = InstallerPackageKind.ClientOnly;
            else if (a.Equals("/KIND=full", StringComparison.OrdinalIgnoreCase)) opts.PackageKind = InstallerPackageKind.FullSuite;
        }

        using var singleInstanceMutex = new Mutex(true, @"Global\ChecklistBridge_Setup_Mutex", out bool isNewInstance);
        if (!isNewInstance)
        {
            if (!opts.Silent)
            {
                MessageBox.Show(
                    "Другой экземпляр мастера установки «Редактор бизнес-процессов» уже запущен.",
                    AppBranding.ProductTitleWithDemo,
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            return InstallerExitCodes.ProcessLocked;
        }

        BridgeLogger logger;
        try
        {
            logger = new BridgeLogger(
                opts.PackageKind == InstallerPackageKind.ClientOnly ? "Setup-Client" : "Setup-Full",
                opts.ExplicitLogPath);
        }
        catch
        {
            // Если нет прав на %ProgramData% (без UAC) — пишем в временную папку пользователя
            string fallback = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ChecklistBridge-Setup-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            logger = new BridgeLogger("Setup", fallback);
        }

        logger.Info($"Старт установщика ({opts.PackageKind}, режим: {opts.Mode}, тихий режим: {opts.Silent}).");

        if (!SystemRequirementsChecker.IsAdministrator())
        {
            logger.Warn("Установщик запущен без прав администратора.");
            if (!opts.Silent)
            {
                MessageBox.Show(
                    "Для установки в Program Files, регистрации службы и записи параметров требуются права администратора.",
                    AppBranding.ProductTitleWithDemo,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            return InstallerExitCodes.ElevationRequired;
        }

        if (opts.Silent)
        {
            var engine = new PayloadInstallerEngine(hostAssembly, logger);
            var res = Task.Run(() => engine.ExecuteAsync(opts, null, CancellationToken.None)).GetAwaiter().GetResult();
            logger.Info($"Тихий режим завершён с кодом {res.ExitCode}: {res.SummaryMessage}");
            return res.ExitCode;
        }

        string splashText = opts.Mode == InstallerOperationMode.Uninstall
            ? "Подготовка удаления компонентов…"
            : "Проверка системы и подготовка мастера установки…";
        var splash = new SplashWindow(splashText);
        splash.Show();

        var wizard = new InstallerWizardWindow(hostAssembly, opts, logger);
        splash.Close();

        app.MainWindow = wizard;
        wizard.ShowDialog();
        return wizard.FinalExitCode;
    }
}
