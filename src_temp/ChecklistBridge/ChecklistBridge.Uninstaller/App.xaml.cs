using System.Windows;
using ChecklistBridge.Installer.Common;

namespace ChecklistBridge.Uninstaller;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var defaultArgs = e.Args.Length == 0 ? new[] { "/MODE=uninstall" } : e.Args;
        int code = InstallerEntryRunner.Run(this, typeof(App).Assembly, InstallerPackageKind.FullSuite, defaultArgs);
        Shutdown(code);
    }
}
