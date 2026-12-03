using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using ChecklistBridge.Core.Configuration;

namespace ChecklistBridge.Installer.Common;

public partial class InstallerWizardWindow : Window
{
    private readonly Assembly _hostAssembly;
    private readonly InstallerOptions _options;
    private readonly BridgeLogger _logger;
    private SystemPrecheckReport _precheck;
    private CancellationTokenSource? _installCts;
    private int _currentPage;
    private bool _isExecuting;
    private bool _oneSDialogShownOrConfirmed;
    public int FinalExitCode { get; private set; } = InstallerExitCodes.CancelledByUser;

    public InstallerWizardWindow(Assembly hostAssembly, InstallerOptions options, BridgeLogger logger)
    {
        InitializeComponent();
        _hostAssembly = hostAssembly;
        _options = options;
        _logger = logger;

        string kindLabel = _options.PackageKind == InstallerPackageKind.ClientOnly
            ? "Установщик №1 — Клиент (WPF)"
            : "Установщик №2 — Полная установка (WPF + Веб-служба + 1С)";

        Title = $"{kindLabel} | {AppBranding.ProductTitleWithDemo}";
        HeaderTitleText.Text = AppBranding.ProductName;
        HeaderSubtitleText.Text = kindLabel;
        VersionBadgeText.Text = $"Версия {AppBranding.ProductVersion}";

        _precheck = SystemRequirementsChecker.Run(_options.InstallDir, _options.PackageKind, _options.WebPort);
        InitializeWelcomeAndFields();
        ShowPage(_options.Mode == InstallerOperationMode.Uninstall ? 4 : 0);

        if (_options.Mode == InstallerOperationMode.Uninstall)
        {
            Loaded += async (_, _) => await StartExecutionAsync();
        }
    }

    private void InitializeWelcomeAndFields()
    {
        WelcomeDescription.Text = _options.PackageKind == InstallerPackageKind.ClientOnly
            ? "Этот мастер установит настольное приложение «Редактор бизнес-процессов» (WPF), необходимые зависимости Visual C++ x64 и ярлыки запуска."
            : "Этот мастер установит полный комплекс: WPF-редактор, веб-приложение в виде службы Windows ChecklistBridgeWeb (Kestrel) и модуль синхронизации с 1С:Предприятие.";

        PrecheckSummaryText.Text =
            $"ОС:               {_precheck.OsDescription}\n" +
            $"Права админа:     {(_precheck.IsAdmin ? "Да" : "Нет (требуется UAC)")}\n" +
            $"Свободно на диске: {_precheck.FreeSpaceMb} МБ (требуется {_precheck.RequiredSpaceMb} МБ)\n" +
            $"VC++ x64:         {(_precheck.VcRedistInstalled ? $"Установлен ({_precheck.VcRedistVersion})" : "Будет установлен из комплекта")}\n" +
            $"Ожидает перезагр.: {(_precheck.RebootPending ? "Да (рекомендуется после установки)" : "Нет")}";

        if (!string.IsNullOrWhiteSpace(_precheck.ExistingInstallDir))
        {
            _options.InstallDir = _precheck.ExistingInstallDir;
            ExistingModePanel.Visibility = Visibility.Visible;
            ExistingVersionText.Text = $"Обнаружена установленная версия ({_precheck.ExistingVersion ?? "1.0.0"}) в папке: {_precheck.ExistingInstallDir}";
            if (!PayloadInstallerEngine.HasEmbeddedPayload(_hostAssembly))
            {
                ModeUpgradeRadio.IsEnabled = false;
                ModeUpgradeRadio.Visibility = Visibility.Collapsed;
                if (_options.Mode == InstallerOperationMode.Modify)
                    ModeModifyRadio.IsChecked = true;
                else
                    ModeUninstallRadio.IsChecked = true;
            }
            else if (_options.Mode == InstallerOperationMode.Modify)
            {
                ModeModifyRadio.IsChecked = true;
            }
        }

        InstallDirBox.Text = _options.InstallDir;
        UserDataDirBox.Text = _options.UserDataDir;
        FullComponentsPanel.Visibility = _options.PackageKind == InstallerPackageKind.FullSuite
            ? Visibility.Visible
            : Visibility.Collapsed;

        // Загружаем сохранённую конфигурацию 1С, если выполняется повторный запуск/изменение
        if (File.Exists(AppPaths.ServerConfigPath))
        {
            var srv = BridgeConfigStore.LoadServerConfig();
            _options.WebPort = srv.Port > 0 ? srv.Port : 5000;
            _options.AllowNetworkAccess = srv.AllowNetworkAccess;
            _options.OneSPlatformPath = srv.OneSPlatformPath;
            _options.OneSInfobasePath = srv.OneSInfobasePath;
            _options.UseDemoInfobase = srv.UseDemoInfobase;
            _options.OneSUsername = srv.OneSUsername;
            WebPortBox.Text = _options.WebPort.ToString();
            AllowNetworkCheck.IsChecked = _options.AllowNetworkAccess;
            OneSUserBox.Text = _options.OneSUsername;
            if (!string.IsNullOrEmpty(srv.OneSPlatformPath) || !srv.UseDemoInfobase)
            {
                _oneSDialogShownOrConfirmed = true;
            }
        }

        UpdateDiskSpaceNote();
        UpdatePortStatus();
        RefreshOneSSummaryText();
    }

    private void UpdateDiskSpaceNote()
    {
        long free = SystemRequirementsChecker.GetFreeSpaceMb(InstallDirBox.Text);
        DiskSpaceNoteText.Text = $"Свободно на выбранном диске: {free} МБ (минимум {_precheck.RequiredSpaceMb} МБ).";
    }

    private void UpdatePortStatus()
    {
        if (PortStatusText == null) return;
        if (!int.TryParse(WebPortBox.Text.Trim(), out int port) || port < 1 || port > 65535)
        {
            PortStatusText.Text = "Укажите порт от 1 до 65535";
            PortStatusText.Foreground = Brushes.Crimson;
            return;
        }

        if (SystemRequirementsChecker.IsPortInUse(port))
        {
            int freePort = SystemRequirementsChecker.FindNextFreePort(port);
            PortStatusText.Text = $"Порт {port} занят! Рекомендуется свободный порт: {freePort}";
            PortStatusText.Foreground = Brushes.DarkOrange;
        }
        else
        {
            PortStatusText.Text = $"Порт {port} свободен";
            PortStatusText.Foreground = Brushes.ForestGreen;
        }
    }

    private void WebPortBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        UpdatePortStatus();
    }

    private void RefreshOneSSummaryText()
    {
        string plat = string.IsNullOrWhiteSpace(_options.OneSPlatformPath) ? "не выбрана (без COM-синхронизации)" : _options.OneSPlatformPath;
        string ib = _options.UseDemoInfobase
            ? "встроенная демо-база"
            : (string.IsNullOrWhiteSpace(_options.OneSInfobasePath) ? "не выбрана" : _options.OneSInfobasePath);
        OneSSummaryText.Text = $"Платформа 1С: {plat}\nИнформационная база: {ib}";
    }

    private void ShowPage(int index)
    {
        _currentPage = index;
        PageWelcome.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageLicense.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        PageOptions.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageOneS.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        PageProgress.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;
        PageFinish.Visibility = index == 5 ? Visibility.Visible : Visibility.Collapsed;

        BackButton.Visibility = (index is 1 or 2 or 3) ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Visibility = index == 5 ? Visibility.Collapsed : Visibility.Visible;

        if (index == 0)
        {
            NextButton.Content = "Далее";
            NextButton.IsEnabled = _precheck.Is64BitOs && _precheck.IsSupportedWindowsVersion;
        }
        else if (index == 2 && _options.PackageKind == InstallerPackageKind.ClientOnly)
        {
            NextButton.Content = "Установить";
        }
        else if (index == 3)
        {
            NextButton.Content = "Установить";
        }
        else if (index == 4)
        {
            BackButton.Visibility = Visibility.Collapsed;
            NextButton.IsEnabled = false;
        }
        else if (index == 5)
        {
            NextButton.Content = "Готово";
            NextButton.IsEnabled = true;
        }
        else
        {
            NextButton.Content = "Далее";
            NextButton.IsEnabled = true;
        }
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPage == 0)
        {
            if (ExistingModePanel.Visibility == Visibility.Visible)
            {
                if (ModeUninstallRadio.IsChecked == true)
                {
                    _options.Mode = InstallerOperationMode.Uninstall;
                    ShowPage(4);
                    await StartExecutionAsync();
                    return;
                }
                _options.Mode = ModeModifyRadio.IsChecked == true
                    ? InstallerOperationMode.Modify
                    : InstallerOperationMode.Upgrade;
            }
            ShowPage(1);
            return;
        }

        if (_currentPage == 1)
        {
            if (AcceptTermsCheck.IsChecked != true)
            {
                MessageBox.Show("Для продолжения необходимо принять условия демонстрационной версии.", "Условия использования", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            ShowPage(2);
            return;
        }

        if (_currentPage == 2)
        {
            if (!ValidatePageOptions()) return;

            if (_options.PackageKind == InstallerPackageKind.FullSuite && _options.InstallOneSSync)
            {
                ShowPage(3);
                if (!_oneSDialogShownOrConfirmed)
                {
                    OpenOneSDialog();
                }
                return;
            }

            ShowPage(4);
            await StartExecutionAsync();
            return;
        }

        if (_currentPage == 3)
        {
            _options.OneSUsername = OneSUserBox.Text.Trim();
            _options.OneSPassword = OneSPassBox.Password;

            if (_options.InstallOneSSync && string.IsNullOrWhiteSpace(_options.OneSPlatformPath))
            {
                var answer = MessageBox.Show(
                    "Путь к платформе 1С не указан.\nНажмите «Да», чтобы открыть окно выбора расположения 1С, или «Нет», чтобы продолжить без синхронизации 1С (демо-режим).",
                    "Расположение 1С",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);
                if (answer == MessageBoxResult.Cancel) return;
                if (answer == MessageBoxResult.Yes)
                {
                    OpenOneSDialog();
                    return;
                }
                _options.InstallOneSSync = false;
            }

            ShowPage(4);
            await StartExecutionAsync();
            return;
        }

        if (_currentPage == 5)
        {
            LaunchSelectedOutputs();
            Close();
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPage > 0 && _currentPage < 4)
        {
            ShowPage(_currentPage - 1);
        }
    }

    private bool ValidatePageOptions()
    {
        string installDir = InstallDirBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(installDir))
        {
            MessageBox.Show("Укажите папку установки.", "Проверка параметров", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        _options.InstallDir = installDir;
        _options.UserDataDir = string.IsNullOrWhiteSpace(UserDataDirBox.Text) ? AppPaths.LocalUserRoot : UserDataDirBox.Text.Trim();
        _options.CreateStartMenuShortcuts = StartMenuShortcutCheck.IsChecked == true;
        _options.CreateDesktopShortcut = DesktopShortcutCheck.IsChecked == true;

        long free = SystemRequirementsChecker.GetFreeSpaceMb(installDir);
        if (free < _precheck.RequiredSpaceMb)
        {
            MessageBox.Show($"На выбранном диске недостаточно места ({free} МБ < {_precheck.RequiredSpaceMb} МБ).", "Недостаточно места", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        if (_options.PackageKind == InstallerPackageKind.FullSuite)
        {
            _options.InstallWpfClient = CompWpfCheck.IsChecked == true;
            _options.InstallWebService = CompWebCheck.IsChecked == true;
            _options.InstallOneSSync = CompOneSCheck.IsChecked == true;
            _options.AllowNetworkAccess = AllowNetworkCheck.IsChecked == true;

            if (!_options.InstallWpfClient && !_options.InstallWebService)
            {
                MessageBox.Show("Выберите хотя бы один устанавливаемый компонент.", "Выбор компонентов", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (!int.TryParse(WebPortBox.Text.Trim(), out int port) || port < 1 || port > 65535)
            {
                MessageBox.Show("Укажите корректный TCP-порт (от 1 до 65535).", "Проверка порта", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (_options.InstallWebService && SystemRequirementsChecker.IsPortInUse(port))
            {
                int freePort = SystemRequirementsChecker.FindNextFreePort(port);
                var res = MessageBox.Show(
                    $"Порт {port} сейчас занят. Переключить установку на свободный порт {freePort}?",
                    "Порт занят",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Warning);
                if (res == MessageBoxResult.Cancel) return false;
                if (res == MessageBoxResult.Yes)
                {
                    port = freePort;
                    WebPortBox.Text = freePort.ToString();
                }
            }
            _options.WebPort = port;
        }

        return true;
    }

    private void BrowseInstallDir_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Выберите папку установки" };
        if (dlg.ShowDialog() == true)
        {
            InstallDirBox.Text = Path.Combine(dlg.FolderName, AppBranding.TechnicalName);
            UpdateDiskSpaceNote();
        }
    }

    private void BrowseUserDataDir_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Выберите папку пользовательских данных" };
        if (dlg.ShowDialog() == true) UserDataDirBox.Text = dlg.FolderName;
    }

    private void OpenOneSDialog_Click(object sender, RoutedEventArgs e) => OpenOneSDialog();

    private void GitHubLink_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch { }
        e.Handled = true;
    }

    private void OpenOneSDialog()
    {
        string initialPlat = string.IsNullOrWhiteSpace(_options.OneSPlatformPath)
            ? (OneSEnvironmentValidator.SuggestPlatformDirectoryFromRegistry() ?? string.Empty)
            : _options.OneSPlatformPath;

        var dlg = new OneSLocationDialog(
            initialPlat,
            _options.OneSInfobasePath,
            _options.UseDemoInfobase,
            OneSUserBox.Text.Trim(),
            OneSPassBox.Password,
            !_options.InstallOneSSync)
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true)
        {
            _oneSDialogShownOrConfirmed = true;
            _options.OneSPlatformPath = dlg.SelectedPlatformPath;
            _options.OneSInfobasePath = dlg.SelectedInfobasePath;
            _options.UseDemoInfobase = dlg.SelectedUseDemoInfobase;
            _options.OneSUsername = dlg.SelectedUsername;
            _options.OneSPassword = dlg.SelectedPassword;
            OneSUserBox.Text = dlg.SelectedUsername;
            OneSPassBox.Password = dlg.SelectedPassword;
            if (dlg.ContinueWithoutOneS)
            {
                _options.InstallOneSSync = false;
                CompOneSCheck.IsChecked = false;
            }
            else
            {
                _options.InstallOneSSync = true;
                CompOneSCheck.IsChecked = true;
            }
            RefreshOneSSummaryText();
        }
    }

    private void TestOneSConnection_Click(object sender, RoutedEventArgs e)
    {
        bool portOk = !SystemRequirementsChecker.IsPortInUse(_options.WebPort);
        if (string.IsNullOrWhiteSpace(_options.OneSPlatformPath))
        {
            OneSTestResultText.Text = $"Веб-порт {_options.WebPort}: {(portOk ? "свободен" : "занят")}. 1С: платформа не выбрана (автономный демо-режим).";
            OneSTestResultText.Foreground = Brushes.DarkGoldenrod;
            return;
        }

        var platRes = OneSEnvironmentValidator.ValidatePlatformDirectory(_options.OneSPlatformPath);
        if (!platRes.IsValid || !platRes.Is64Bit || !platRes.HasComConnector)
        {
            OneSTestResultText.Text = $"Ошибка проверки 1С: {platRes.Message}";
            OneSTestResultText.Foreground = Brushes.Crimson;
            return;
        }

        if (!_options.UseDemoInfobase)
        {
            var ibRes = OneSEnvironmentValidator.ValidateInfobaseDirectory(_options.OneSInfobasePath);
            if (!ibRes.IsValid)
            {
                OneSTestResultText.Text = $"Ошибка базы 1С: {ibRes.Message}";
                OneSTestResultText.Foreground = Brushes.Crimson;
                return;
            }
        }

        OneSTestResultText.Text = $"Проверка успешна: {platRes.Message} Веб-порт {_options.WebPort}: {(portOk ? "свободен" : "занят")}.";
        OneSTestResultText.Foreground = Brushes.ForestGreen;
    }

    private async Task StartExecutionAsync()
    {
        _isExecuting = true;
        _installCts = new CancellationTokenSource();
        ProgressTitleText.Text = _options.Mode == InstallerOperationMode.Uninstall
            ? "Удаление компонентов…"
            : "Установка и настройка компонентов…";
        ProgressLogList.Items.Clear();

        var progress = new Progress<(int Percent, string Step)>(item =>
        {
            InstallProgressBar.Value = item.Percent;
            CurrentStepText.Text = item.Step;
            ProgressLogList.Items.Add($"[{DateTime.Now:HH:mm:ss}] {item.Step}");
            if (ProgressLogList.Items.Count > 0)
            {
                ProgressLogList.ScrollIntoView(ProgressLogList.Items[ProgressLogList.Items.Count - 1]);
            }
        });

        var engine = new PayloadInstallerEngine(_hostAssembly, _logger);
        var result = await Task.Run(() => engine.ExecuteAsync(_options, progress, _installCts.Token));

        _isExecuting = false;
        FinalExitCode = result.ExitCode;

        FinishHeadlineText.Text = result.ExitCode is InstallerExitCodes.Success or InstallerExitCodes.RebootRequired
            ? (_options.Mode == InstallerOperationMode.Uninstall ? "Удаление завершено" : "Установка успешно завершена")
            : "Операция завершена с ошибкой";
        FinishSummaryText.Text = result.SummaryMessage;
        FinishLogPathText.Text = $"Журнал установки сохранён: {result.LogFilePath}";

        bool success = result.ExitCode is InstallerExitCodes.Success or InstallerExitCodes.RebootRequired;
        if (success)
        {
            FinishStatusBox.Background = new SolidColorBrush(Color.FromRgb(240, 253, 244));
            FinishStatusBox.BorderBrush = new SolidColorBrush(Color.FromRgb(34, 197, 94));
            FinishSummaryText.Foreground = new SolidColorBrush(Color.FromRgb(22, 101, 52));
        }
        else
        {
            FinishStatusBox.Background = new SolidColorBrush(Color.FromRgb(254, 242, 242));
            FinishStatusBox.BorderBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            FinishSummaryText.Foreground = new SolidColorBrush(Color.FromRgb(153, 27, 27));
        }

        LaunchOnExitCheck.Visibility = (success && _options.Mode != InstallerOperationMode.Uninstall && _options.InstallWpfClient)
            ? Visibility.Visible
            : Visibility.Collapsed;
        OpenWebOnExitCheck.Visibility = (success && _options.Mode != InstallerOperationMode.Uninstall && _options.PackageKind == InstallerPackageKind.FullSuite && _options.InstallWebService)
            ? Visibility.Visible
            : Visibility.Collapsed;

        ShowPage(5);
    }

    private void LaunchSelectedOutputs()
    {
        if (_options.Mode == InstallerOperationMode.Uninstall) return;

        if (OpenWebOnExitCheck.Visibility == Visibility.Visible && OpenWebOnExitCheck.IsChecked == true)
        {
            try
            {
                Process.Start(new ProcessStartInfo($"http://127.0.0.1:{_options.WebPort}/") { UseShellExecute = true });
            }
            catch { }
        }

        if (LaunchOnExitCheck.Visibility == Visibility.Visible && LaunchOnExitCheck.IsChecked == true)
        {
            string wpfExe = Path.Combine(_options.InstallDir, "WPF_App", "ChecklistBridge.Wpf.exe");
            if (File.Exists(wpfExe))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(wpfExe)
                    {
                        WorkingDirectory = Path.GetDirectoryName(wpfExe),
                        UseShellExecute = true
                    });
                }
                catch { }
            }
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_isExecuting)
        {
            var res = MessageBox.Show("Прервать установку и откатить внесённые изменения?", "Отмена установки", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                _installCts?.Cancel();
            }
            return;
        }
        FinalExitCode = InstallerExitCodes.CancelledByUser;
        Close();
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_isExecuting)
        {
            e.Cancel = true;
            Cancel_Click(this, new RoutedEventArgs());
        }
    }
}
