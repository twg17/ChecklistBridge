using System.Windows;
using ChecklistBridge.Installer.Common;

namespace ChecklistBridge.Installer.Client;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        int code = InstallerEntryRunner.Run(this, typeof(App).Assembly, InstallerPackageKind.ClientOnly, e.Args);
        Shutdown(code);
    }
}
