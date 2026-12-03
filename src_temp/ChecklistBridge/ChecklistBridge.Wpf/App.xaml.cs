using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ChecklistBridge.Core.Configuration;

namespace ChecklistBridge.Wpf;

/// <summary>
/// Точка входа WPF-клиента «Редактор бизнес-процессов».
/// </summary>
public partial class App : Application
{
    private BridgeLogger? _logger;

    protected override void OnStartup(StartupEventArgs e)
    {
        AppPaths.EnsureUserLocalStructure();
        string wpfLogFile = Path.Combine(AppPaths.LocalUserRoot, "logs", $"ChecklistBridge.Wpf-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        _logger = new BridgeLogger("ChecklistBridge.Wpf", wpfLogFile);
        _logger.Info($"Запуск WPF-клиента ({AppBranding.ProductTitleWithDemo}), аргументы: {string.Join(" ", e.Args)}");

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        base.OnStartup(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.Error("Необработанное исключение UI", e.Exception);
        MessageBox.Show(
            $"Произошла ошибка интерфейса:\n{e.Exception.Message}\n\nПодробности записаны в журнал:\n{_logger?.LogFilePath}",
            AppBranding.ProductTitleWithDemo,
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            _logger?.Error("Критическая ошибка приложения", ex);
        }
    }
}

