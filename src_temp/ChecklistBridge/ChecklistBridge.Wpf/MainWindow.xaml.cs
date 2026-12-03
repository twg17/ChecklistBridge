using System;
using System.Linq;
using System.Windows;
using ChecklistBridge.Wpf.ViewModels;
using ChecklistBridge.Wpf.Views;

namespace ChecklistBridge.Wpf;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _suppressPasswordSync;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;

        SyncPasswordBoxFromViewModel();

        Loaded += (_, _) =>
        {
            var args = Environment.GetCommandLineArgs();
            if (args.Any(a => a.Equals("--settings", StringComparison.OrdinalIgnoreCase) ||
                              a.Equals("--setup", StringComparison.OrdinalIgnoreCase)))
            {
                OpenSettingsDialog();
            }
        };
    }

    private void SyncPasswordBoxFromViewModel()
    {
        _suppressPasswordSync = true;
        PasswordBoxField.Password = _viewModel.Password;
        _suppressPasswordSync = false;
    }

    private void PasswordBoxField_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressPasswordSync) return;
        if (sender is System.Windows.Controls.PasswordBox pb)
        {
            _viewModel.Password = pb.Password;
        }
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        OpenSettingsDialog();
    }

    private void OpenSettingsDialog()
    {
        var dlg = new SettingsWindow(_viewModel.CurrentSettings) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            _viewModel.ApplySettings(dlg.UpdatedUserSettings);
            SyncPasswordBoxFromViewModel();
        }
    }

    private void AboutButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new AboutWindow { Owner = this };
        dlg.ShowDialog();
    }
}
