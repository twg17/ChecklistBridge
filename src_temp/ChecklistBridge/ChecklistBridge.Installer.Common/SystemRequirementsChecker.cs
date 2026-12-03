using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Principal;
using Microsoft.Win32;

namespace ChecklistBridge.Installer.Common;

public sealed class SystemPrecheckReport
{
    public bool IsAdmin { get; init; }
    public bool Is64BitOs { get; init; }
    public bool IsSupportedWindowsVersion { get; init; }
    public string OsDescription { get; init; } = string.Empty;
    public bool RebootPending { get; init; }
    public bool VcRedistInstalled { get; init; }
    public string VcRedistVersion { get; init; } = string.Empty;
    public long FreeSpaceMb { get; init; }
    public long RequiredSpaceMb { get; init; }
    public bool HasEnoughDiskSpace => FreeSpaceMb >= RequiredSpaceMb;
    public string? ExistingInstallDir { get; init; }
    public string? ExistingVersion { get; init; }
    public bool PortAvailable { get; init; }
    public int SuggestedFreePort { get; init; }
    public List<string> RunningProcesses { get; init; } = new();
}

/// <summary>
/// Проверка системных требований, прав администратора, зависимостей, порта и запущенных процессов.
/// </summary>
public static class SystemRequirementsChecker
{
    public const string ClientUninstallKeyName = "ChecklistBridge_Client";
    public const string FullUninstallKeyName = "ChecklistBridge_Full";

    public static SystemPrecheckReport Run(string targetInstallDir, InstallerPackageKind kind, int desiredPort)
    {
        bool isAdmin = IsAdministrator();
        bool is64 = Environment.Is64BitOperatingSystem;
        var ver = Environment.OSVersion.Version;
        bool osOk = OperatingSystem.IsWindows() && (ver.Major > 10 || (ver.Major == 10 && ver.Build >= 10240));

        string osDesc = $"{Environment.OSVersion.VersionString} ({(is64 ? "x64" : "x86")})";
        bool rebootPending = DetectPendingReboot();
        (bool vcOk, string vcVer) = CheckVcRedistX64();

        long reqMb = kind == InstallerPackageKind.ClientOnly ? 260 : 950;
        long freeMb = GetFreeSpaceMb(targetInstallDir);

        (string? existingDir, string? existingVer) = DetectPreviousInstallation(kind);
        bool portFree = !IsPortInUse(desiredPort);
        int suggestedPort = portFree ? desiredPort : FindNextFreePort(desiredPort);

        var running = DetectRunningTargetProcesses();

        return new SystemPrecheckReport
        {
            IsAdmin = isAdmin,
            Is64BitOs = is64,
            IsSupportedWindowsVersion = osOk,
            OsDescription = osDesc,
            RebootPending = rebootPending,
            VcRedistInstalled = vcOk,
            VcRedistVersion = vcVer,
            FreeSpaceMb = freeMb,
            RequiredSpaceMb = reqMb,
            ExistingInstallDir = existingDir,
            ExistingVersion = existingVer,
            PortAvailable = portFree,
            SuggestedFreePort = suggestedPort,
            RunningProcesses = running
        };
    }

    public static bool IsAdministrator()
    {
        if (!OperatingSystem.IsWindows()) return false;
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static (bool Installed, string Version) CheckVcRedistX64()
    {
        if (!OperatingSystem.IsWindows()) return (false, string.Empty);
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64");
            if (key != null)
            {
                int installed = Convert.ToInt32(key.GetValue("Installed") ?? 0);
                string ver = Convert.ToString(key.GetValue("Version")) ?? string.Empty;
                int major = Convert.ToInt32(key.GetValue("Major") ?? 0);
                int minor = Convert.ToInt32(key.GetValue("Minor") ?? 0);
                if (installed == 1 && (major > 14 || (major == 14 && minor >= 30)))
                {
                    return (true, ver);
                }
            }
        }
        catch
        {
        }
        return (false, string.Empty);
    }

    public static bool DetectPendingReboot()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var cbs = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
            if (cbs != null) return true;

            using var wu = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            if (wu != null) return true;
        }
        catch
        {
        }
        return false;
    }

    public static long GetFreeSpaceMb(string path)
    {
        try
        {
            string root = Path.GetPathRoot(Path.GetFullPath(path)) ?? "C:\\";
            var drive = new DriveInfo(root);
            return drive.AvailableFreeSpace / (1024 * 1024);
        }
        catch
        {
            return 0;
        }
    }

    public static (string? InstallDir, string? Version) DetectPreviousInstallation(InstallerPackageKind kind)
    {
        if (!OperatingSystem.IsWindows()) return (null, null);

        string keyName = kind == InstallerPackageKind.ClientOnly ? ClientUninstallKeyName : FullUninstallKeyName;
        string? found = ReadUninstallKey(keyName);
        if (found != null)
        {
            using var k = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{keyName}");
            return (found, k?.GetValue("DisplayVersion") as string);
        }
        return (null, null);
    }

    private static string? ReadUninstallKey(string keyName)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{keyName}");
            return k?.GetValue("InstallLocation") as string;
        }
        catch
        {
            return null;
        }
    }

    public static bool IsPortInUse(int port)
    {
        try
        {
            var props = IPGlobalProperties.GetIPGlobalProperties();
            return props.GetActiveTcpListeners().Any(ep => ep.Port == port);
        }
        catch
        {
            return false;
        }
    }

    public static int FindNextFreePort(int startPort)
    {
        for (int p = startPort + 1; p <= Math.Min(65535, startPort + 100); p++)
        {
            if (!IsPortInUse(p)) return p;
        }
        return startPort;
    }

    public static List<string> DetectRunningTargetProcesses()
    {
        var names = new[] { "ChecklistBridge.Wpf", "ChecklistBridge.Web" };
        var found = new List<string>();
        foreach (string n in names)
        {
            try
            {
                if (Process.GetProcessesByName(n).Length > 0) found.Add(n);
            }
            catch
            {
            }
        }
        return found;
    }
}
