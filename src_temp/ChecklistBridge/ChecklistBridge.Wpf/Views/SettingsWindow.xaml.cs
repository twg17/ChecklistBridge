using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using ChecklistBridge.Core.Configuration;

namespace ChecklistBridge.Wpf.Views;

public partial class SettingsWindow : Window
{
    public ClientUserSettings UpdatedUserSettings { get; private set; }
    private readonly ServerBridgeConfig _serverConfig;

    public SettingsWindow(ClientUserSettings current)
    {
        InitializeComponent();
        UpdatedUserSettings = new ClientUserSettings
        {
            Language = current.Language,
            ServerUrl = current.ServerUrl,
            Username = current.Username,
            EncryptedPassword = current.EncryptedPassword,
            DataFolder = string.IsNullOrWhiteSpace(current.DataFolder) ? AppPaths.LocalUserRoot : current.DataFolder,
            FirstRunCompleted = true
        };

        DataFolderBox.Text = UpdatedUserSettings.DataFolder;
        ServerUrlBox.Text = string.IsNullOrWhiteSpace(UpdatedUserSettings.ServerUrl) ? "http://127.0.0.1:5000" : UpdatedUserSettings.ServerUrl;
        UsernameBox.Text = UpdatedUserSettings.Username;
        PasswordBox.Password = current.GetPasswordPlain();

        _serverConfig = BridgeConfigStore.LoadServerConfig();
        UseOneSSyncCheck.IsChecked = _serverConfig.OneSEnabled;
        OneSPlatformBox.Text = _serverConfig.OneSPlatformPath;
        OneSInfobaseBox.Text = _serverConfig.OneSInfobasePath;
        UseDemoBaseCheck.IsChecked = _serverConfig.UseDemoInfobase;
        OneSSection.Visibility = Visibility.Visible;
        UpdateOneSFieldsState();
    }

    private void UpdateOneSFieldsState()
    {
        bool enabled = UseOneSSyncCheck.IsChecked == true;
        OneSFieldsPanel.IsEnabled = enabled;
        if (!enabled)
        {
            OneSValidationNote.Text = "Синхронизация с 1С отключена — используется автономный локальный режим.";
        }
    }

    private void UseOneSSyncCheck_Changed(object sender, RoutedEventArgs e)
    {
        UpdateOneSFieldsState();
    }

    private void BrowseDataFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Выберите папку локальных данных"
        };
        if (Directory.Exists(DataFolderBox.Text)) dlg.InitialDirectory = DataFolderBox.Text;
        if (dlg.ShowDialog() == true)
        {
            DataFolderBox.Text = dlg.FolderName;
        }
    }

    private void BrowseOneSPlatform_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Укажите папку платформы 1С (где 1cv8.exe / comcntr.dll)"
        };
        if (Directory.Exists(OneSPlatformBox.Text)) dlg.InitialDirectory = OneSPlatformBox.Text;
        if (dlg.ShowDialog() == true)
        {
            OneSPlatformBox.Text = dlg.FolderName;
            var check = OneSEnvironmentValidator.ValidatePlatformDirectory(dlg.FolderName);
            OneSValidationNote.Text = check.Message;
            if (check.IsValid && !string.IsNullOrEmpty(check.PlatformBinDirectory))
            {
                OneSPlatformBox.Text = check.PlatformBinDirectory;
            }
        }
    }

    private void BrowseOneSInfobase_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Укажите папку информационной базы 1С (где 1Cv8.1CD)"
        };
        if (Directory.Exists(OneSInfobaseBox.Text)) dlg.InitialDirectory = OneSInfobaseBox.Text;
        if (dlg.ShowDialog() == true)
        {
            OneSInfobaseBox.Text = dlg.FolderName;
            var check = OneSEnvironmentValidator.ValidateInfobaseDirectory(dlg.FolderName);
            OneSValidationNote.Text = check.Message;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string url = ServerUrlBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out _))
        {
            MessageBox.Show("Укажите корректный URL веб-шлюза (например, http://127.0.0.1:5000).", "Проверка настроек", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        UpdatedUserSettings.DataFolder = string.IsNullOrWhiteSpace(DataFolderBox.Text) ? AppPaths.LocalUserRoot : DataFolderBox.Text.Trim();
        UpdatedUserSettings.ServerUrl = url.TrimEnd('/');
        UpdatedUserSettings.Username = UsernameBox.Text.Trim();
        UpdatedUserSettings.SetPasswordPlain(PasswordBox.Password);
        UpdatedUserSettings.FirstRunCompleted = true;

        try
        {
            Directory.CreateDirectory(UpdatedUserSettings.DataFolder);
            BridgeConfigStore.SaveClientSettings(UpdatedUserSettings);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось сохранить пользовательские настройки: {ex.Message}", "Ошибка сохранения", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        bool oneSEnabled = UseOneSSyncCheck.IsChecked == true;
        string plat = OneSPlatformBox.Text.Trim();
        string ib = OneSInfobaseBox.Text.Trim();

        if (oneSEnabled)
        {
            if (!string.IsNullOrEmpty(plat))
            {
                var pCheck = OneSEnvironmentValidator.ValidatePlatformDirectory(plat);
                if (!pCheck.IsValid)
                {
                    MessageBox.Show($"Ошибка пути к платформе 1С:\n{pCheck.Message}", "Проверка 1С", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                plat = pCheck.PlatformBinDirectory;
            }

            if (UseDemoBaseCheck.IsChecked != true && !string.IsNullOrEmpty(ib))
            {
                var iCheck = OneSEnvironmentValidator.ValidateInfobaseDirectory(ib);
                if (!iCheck.IsValid)
                {
                    MessageBox.Show($"Ошибка пути к базе 1С:\n{iCheck.Message}", "Проверка 1С", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }
        }

        _serverConfig.OneSEnabled = oneSEnabled;
        _serverConfig.OneSPlatformPath = plat;
        _serverConfig.OneSInfobasePath = ib;
        _serverConfig.UseDemoInfobase = UseDemoBaseCheck.IsChecked == true;
        _serverConfig.OneSUsername = UpdatedUserSettings.Username;
        if (!string.IsNullOrEmpty(PasswordBox.Password))
        {
            _serverConfig.SetOneSPasswordPlain(PasswordBox.Password);
        }

        bool savedServerFile = false;
        try
        {
            BridgeConfigStore.SaveServerConfig(_serverConfig);
            savedServerFile = true;
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось обновить параметры службы на диске: {ex.Message}", "Внимание", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        bool pushedToLiveWeb = TryPushOneSConfigToGateway(
            UpdatedUserSettings.ServerUrl,
            oneSEnabled,
            plat,
            ib,
            _serverConfig.UseDemoInfobase,
            UpdatedUserSettings.Username,
            PasswordBox.Password);

        if (!savedServerFile && !pushedToLiveWeb)
        {
            MessageBox.Show(
                "Пользовательские настройки сохранены. Для изменения системных настроек службы в %ProgramData% запустите приложение от имени администратора или используйте веб-панель.",
                "Нет прав на изменение службы",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        DialogResult = true;
        Close();
    }

    private static bool TryPushOneSConfigToGateway(
        string serverUrl,
        bool oneSEnabled,
        string platformPath,
        string infobasePath,
        bool useDemoInfobase,
        string username,
        string password)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(1500) };
            var payload = JsonSerializer.Serialize(new
            {
                oneSEnabled,
                oneSPlatformPath = platformPath,
                oneSInfobasePath = infobasePath,
                useDemoInfobase,
                oneSUsername = username,
                oneSPassword = password,
                clearPassword = false,
                oneSApacheUrl = string.Empty
            });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = http.PostAsync($"{serverUrl.TrimEnd('/')}/api/ones-config", content).GetAwaiter().GetResult();
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
