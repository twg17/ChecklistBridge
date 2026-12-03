using System.Windows;

namespace ChecklistBridge.Installer.Common;

public partial class SplashWindow : Window
{
    public SplashWindow(string subtitle)
    {
        InitializeComponent();
        SubtitleText.Text = subtitle;
    }
}
