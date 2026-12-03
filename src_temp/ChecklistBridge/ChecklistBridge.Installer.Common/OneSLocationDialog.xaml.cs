using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using ChecklistBridge.Core.Configuration;

namespace ChecklistBridge.Installer.Common;

public partial class OneSLocationDialog : Window
{
    public string SelectedPlatformPath { get; private set; } = string.Empty;
    public string SelectedInfobasePath { get; private set; } = string.Empty;
    public bool SelectedUseDemoInfobase { get; private set; } = true;
    public string SelectedUsername { get; private set; } = string.Empty;
    public string SelectedPassword { get; private set; } = string.Empty;
    public bool ContinueWithoutOneS { get; private set; }

    public OneSLocationDialog(
        string currentPlatformPath,
        string currentInfobasePath,
        bool useDemoInfobase,
        string currentUsername = "",
        string currentPassword = "",
        bool disableOneS = false)
    {
        InitializeComponent();

        PlatformPathBox.Text = currentPlatformPath;
        InfobasePathBox.Text = currentInfobasePath;
        UseDemoBaseCheck.IsChecked = useDemoInfobase;
        UsernameBox.Text = currentUsername;
        PasswordBox.Password = currentPassword;
        DisableOneSCheck.IsChecked = disableOneS;
        UpdateInfobaseInputState();
    }

    private void UpdateInfobaseInputState()
    {
        bool disabled = DisableOneSCheck.IsChecked == true;
        bool useDemo = UseDemoBaseCheck.IsChecked == true;
        OneSPlatformGroup.IsEnabled = !disabled;
        OneSInfobaseGroup.IsEnabled = !disabled;
        OneSCredentialsGroup.IsEnabled = !disabled;
        InfobasePathBox.IsEnabled = !disabled && !useDemo;
    }

    private void DisableOneS_Changed(object sender, RoutedEventArgs e)
    {
        UpdateInfobaseInputState();
        if (DisableOneSCheck.IsChecked == true)
        {
            ShowStatus("Выбран автономный режим без 1С. Нажмите «ОК» для продолжения.", isError: false);
        }
    }

    private void DemoCheck_Changed(object sender, RoutedEventArgs e)
    {
        UpdateInfobaseInputState();
    }

    private void AnyInput_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        StatusBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225));
        StatusBorder.Background = Brushes.White;
    }

    private void SuggestFromRegistry_Click(object sender, RoutedEventArgs e)
    {
        string? suggested = OneSEnvironmentValidator.SuggestPlatformDirectoryFromRegistry();
        if (!string.IsNullOrWhiteSpace(suggested))
        {
            PlatformPathBox.Text = suggested;
            RunValidation(showSuccess: true);
        }
        else
        {
            ShowStatus("Платформа 1С не найдена в реестре Windows. Укажите папку вручную кнопкой «Обзор…».", isError: true);
        }
    }

    private void BrowsePlatform_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Выберите папку платформы 1С (с файлом 1cv8.exe)"
        };
        if (Directory.Exists(PlatformPathBox.Text)) dlg.InitialDirectory = PlatformPathBox.Text;
        if (dlg.ShowDialog() == true)
        {
            PlatformPathBox.Text = dlg.FolderName;
            RunValidation(showSuccess: true);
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
            RunValidation(showSuccess: true);
        }
    }

    private void Validate_Click(object sender, RoutedEventArgs e)
    {
        RunValidation(showSuccess: true);
    }

    private bool RunValidation(bool showSuccess)
    {
        var platRes = OneSEnvironmentValidator.ValidatePlatformDirectory(PlatformPathBox.Text);
        if (!platRes.IsValid)
        {
            ShowStatus(platRes.Message, isError: true);
            return false;
        }

        PlatformPathBox.Text = platRes.PlatformBinDirectory;

        bool useDemo = UseDemoBaseCheck.IsChecked == true;
        string ibMessage = "Будет использована встроенная демо-база.";
        if (!useDemo)
        {
            var ibRes = OneSEnvironmentValidator.ValidateInfobaseDirectory(InfobasePathBox.Text);
            if (!ibRes.IsValid)
            {
                ShowStatus($"{platRes.Message}\n\nОшибка базы 1С: {ibRes.Message}", isError: true);
                return false;
            }
            ibMessage = ibRes.Message;
        }

        if (!platRes.Is64Bit || !platRes.HasComConnector)
        {
            ShowStatus(
                $"{platRes.Message}\n{ibMessage}\n\nВы можете указать 64-разрядную платформу 1С или нажать «Продолжить без синхронизации».",
                isError: true);
            return false;
        }

        if (showSuccess)
        {
            ShowStatus($"Проверка пройдена.\n{platRes.Message}\n{ibMessage}", isError: false);
        }
        return true;
    }

    private void ShowStatus(string text, bool isError)
    {
        ValidationMessageText.Text = text;
        if (isError)
        {
            StatusBorder.Background = new SolidColorBrush(Color.FromRgb(254, 242, 242));
            StatusBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            ValidationMessageText.Foreground = new SolidColorBrush(Color.FromRgb(153, 27, 27));
        }
        else
        {
            StatusBorder.Background = new SolidColorBrush(Color.FromRgb(240, 253, 244));
            StatusBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(34, 197, 94));
            ValidationMessageText.Foreground = new SolidColorBrush(Color.FromRgb(22, 101, 52));
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (DisableOneSCheck.IsChecked == true ||
            (string.IsNullOrWhiteSpace(PlatformPathBox.Text) && string.IsNullOrWhiteSpace(InfobasePathBox.Text)))
        {
            SelectedPlatformPath = string.Empty;
            SelectedInfobasePath = string.Empty;
            SelectedUseDemoInfobase = UseDemoBaseCheck.IsChecked == true;
            SelectedUsername = UsernameBox.Text.Trim();
            SelectedPassword = PasswordBox.Password;
            ContinueWithoutOneS = true;
            DialogResult = true;
            Close();
            return;
        }

        if (!RunValidation(showSuccess: true))
        {
            return;
        }

        SelectedPlatformPath = PlatformPathBox.Text.Trim();
        SelectedUseDemoInfobase = UseDemoBaseCheck.IsChecked == true;
        SelectedInfobasePath = SelectedUseDemoInfobase ? string.Empty : InfobasePathBox.Text.Trim();
        SelectedUsername = UsernameBox.Text.Trim();
        SelectedPassword = PasswordBox.Password;
        ContinueWithoutOneS = false;
        DialogResult = true;
        Close();
    }

    private void ContinueWithoutSync_Click(object sender, RoutedEventArgs e)
    {
        SelectedPlatformPath = string.Empty;
        SelectedInfobasePath = string.Empty;
        SelectedUseDemoInfobase = true;
        SelectedUsername = string.Empty;
        SelectedPassword = string.Empty;
        ContinueWithoutOneS = true;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
