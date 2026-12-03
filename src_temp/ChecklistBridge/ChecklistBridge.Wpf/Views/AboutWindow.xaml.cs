using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using ChecklistBridge.Core.Configuration;

namespace ChecklistBridge.Wpf.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        PathsInfoText.Text =
            $"Настройки пользователя: {AppPaths.UserSettingsPath}\n" +
            $"Данные службы (если установлена): {AppPaths.ProgramDataRoot}";
    }

    private void GitHubLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch { }
        e.Handled = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
