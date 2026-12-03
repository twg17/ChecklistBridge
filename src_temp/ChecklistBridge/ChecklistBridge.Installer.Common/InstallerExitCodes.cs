namespace ChecklistBridge.Installer.Common;

/// <summary>
/// Коды возврата установщиков и деинсталлятора.
/// </summary>
public static class InstallerExitCodes
{
    public const int Success = 0;
    public const int Failed = 1;
    public const int CancelledByUser = 2;
    public const int ElevationRequired = 3;
    public const int UnsupportedPlatform = 4;
    public const int InsufficientDiskSpace = 5;
    public const int ProcessLocked = 6;
    public const int InvalidArgumentsOrPort = 7;
    public const int RebootRequired = 3010;
}

public enum InstallerPackageKind
{
    ClientOnly,
    FullSuite
}

public enum InstallerOperationMode
{
    Install,
    Upgrade,
    Modify,
    Repair,
    Uninstall
}
