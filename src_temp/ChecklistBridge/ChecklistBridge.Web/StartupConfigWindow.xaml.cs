using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using ChecklistBridge.Core.Configuration;

namespace ChecklistBridge.Web;

/// <summary>
/// Компактное стартовое мини-окно настройки запуска веб-шлюза перед открытием консоли CMD.
/// </summary>
public partial class StartupConfigWindow : Window
{
    private readonly ServerBridgeConfig _config;
    public bool OpenBrowserOnStart => OpenBrowserCheck.IsChecked == true;

    public StartupConfigWindow(ServerBridgeConfig config)
    {
        InitializeComponent();
        _config = config;

        PortBox.Text = (_config.Port > 0 && _config.Port <= 65535 ? _config.Port : 5000).ToString();
        AllowNetworkCheck.IsChecked = _config.AllowNetworkAccess;

        DisableOneSCheck.IsChecked = !_config.OneSEnabled;
        PlatformPathBox.Text = _config.OneSPlatformPath;
        InfobasePathBox.Text = _config.OneSInfobasePath;
        UseDemoBaseCheck.IsChecked = _config.UseDemoInfobase;
        UsernameBox.Text = _config.OneSUsername;
        PasswordBox.Password = _config.GetOneSPasswordPlain();
        ShowAgainCheck.IsChecked = _config.ShowLaunchDialog;

        Loaded += (_, _) =>
        {
            Topmost = false;
            Activate();
        };

        UpdateFieldsState();
    }

    private void UpdateFieldsState()
    {
        bool disabled = DisableOneSCheck.IsChecked == true;
        bool useDemo = UseDemoBaseCheck.IsChecked == true;
        OneSFieldsPanel.IsEnabled = !disabled;
        InfobasePathBox.IsEnabled = !disabled && !useDemo;
    }

    private void DisableOneSCheck_Changed(object sender, RoutedEventArgs e)
    {
        UpdateFieldsState();
        if (DisableOneSCheck.IsChecked == true)
        {
            SetStatus("Выбран запуск без 1С — все данные сохраняются локально.", isError: false);
        }
    }

    private void UseDemoBaseCheck_Changed(object sender, RoutedEventArgs e)
    {
        UpdateFieldsState();
    }

    private void SuggestPlatform_Click(object sender, RoutedEventArgs e)
    {
        string? suggested = OneSEnvironmentValidator.SuggestPlatformDirectoryFromRegistry();
        if (!string.IsNullOrWhiteSpace(suggested))
        {
            PlatformPathBox.Text = suggested;
            SetStatus($"Найдена платформа 1С в реестре: {suggested}", isError: false);
        }
        else
        {
            SetStatus("Платформа 1С в реестре не найдена. При необходимости укажите папку вручную или запустите без 1С.", isError: true);
        }
    }

    private void BrowsePlatform_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Выберите папку платформы 1С (где 1cv8.exe / comcntr.dll)"
        };
        if (Directory.Exists(PlatformPathBox.Text)) dlg.InitialDirectory = PlatformPathBox.Text;
        if (dlg.ShowDialog() == true)
        {
            PlatformPathBox.Text = dlg.FolderName;
            var check = OneSEnvironmentValidator.ValidatePlatformDirectory(dlg.FolderName);
            SetStatus(check.Message, !check.IsValid);
            if (check.IsValid && !string.IsNullOrEmpty(check.PlatformBinDirectory))
            {
                PlatformPathBox.Text = check.PlatformBinDirectory;
            }
        }
    }

    private void BrowseInfobase_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Выберите папку информационной базы 1С (где 1Cv8.1CD)"
        };
        if (Directory.Exists(InfobasePathBox.Text)) dlg.InitialDirectory = InfobasePathBox.Text;
        if (dlg.ShowDialog() == true)
        {
            UseDemoBaseCheck.IsChecked = false;
            InfobasePathBox.Text = dlg.FolderName;
            var check = OneSEnvironmentValidator.ValidateInfobaseDirectory(dlg.FolderName);
            SetStatus(check.Message, !check.IsValid);
        }
    }

    private void StartWithoutOneS_Click(object sender, RoutedEventArgs e)
    {
        DisableOneSCheck.IsChecked = true;
        SaveAndClose();
    }

    private void StartServer_Click(object sender, RoutedEventArgs e)
    {
        SaveAndClose();
    }

    private void SaveAndClose()
    {
        if (!int.TryParse(PortBox.Text.Trim(), out int port) || port < 1 || port > 65535)
        {
            SetStatus("Укажите корректный TCP-порт от 1 до 65535.", isError: true);
            return;
        }

        bool oneSEnabled = DisableOneSCheck.IsChecked != true;
        string platformPath = PlatformPathBox.Text.Trim();
        string infobasePath = InfobasePathBox.Text.Trim();
        bool useDemo = UseDemoBaseCheck.IsChecked == true;

        if (oneSEnabled)
        {
            if (!string.IsNullOrEmpty(platformPath))
            {
                var pCheck = OneSEnvironmentValidator.ValidatePlatformDirectory(platformPath);
                if (!pCheck.IsValid)
                {
                    SetStatus($"Ошибка папки платформы 1С: {pCheck.Message}", isError: true);
                    return;
                }
                platformPath = pCheck.PlatformBinDirectory;
            }

            if (!useDemo && !string.IsNullOrEmpty(infobasePath))
            {
                var iCheck = OneSEnvironmentValidator.ValidateInfobaseDirectory(infobasePath);
                if (!iCheck.IsValid)
                {
                    SetStatus($"Ошибка папки базы 1С: {iCheck.Message}", isError: true);
                    return;
                }
            }

            // Если пользователь ничего не заполнял для 1С (ни пути, ни логина), переходим в режим без 1С
            if (string.IsNullOrEmpty(platformPath) && string.IsNullOrEmpty(infobasePath) && string.IsNullOrWhiteSpace(UsernameBox.Text))
            {
                oneSEnabled = false;
            }
        }

        _config.Port = port;
        _config.AllowNetworkAccess = AllowNetworkCheck.IsChecked == true;
        _config.ListenHost = _config.AllowNetworkAccess ? "0.0.0.0" : "127.0.0.1";
        _config.OneSEnabled = oneSEnabled;
        _config.OneSPlatformPath = platformPath;
        _config.OneSInfobasePath = infobasePath;
        _config.UseDemoInfobase = useDemo;
        _config.OneSUsername = UsernameBox.Text.Trim();
        _config.SetOneSPasswordPlain(PasswordBox.Password);
        _config.ShowLaunchDialog = ShowAgainCheck.IsChecked == true;

        try
        {
            BridgeConfigStore.SaveServerConfig(_config);
        }
        catch
        {
            // При запуске без прав записи в ProgramData применяем настройки в текущем сеансе
        }

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void SetStatus(string text, bool isError)
    {
        StatusText.Text = text;
        if (isError)
        {
            StatusBorder.Background = new SolidColorBrush(Color.FromRgb(254, 242, 242));
            StatusBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(153, 27, 27));
        }
        else
        {
            StatusBorder.Background = new SolidColorBrush(Color.FromRgb(240, 253, 244));
            StatusBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(34, 197, 94));
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(22, 101, 52));
        }
    }
}
