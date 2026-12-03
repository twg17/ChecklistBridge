using System;
using System.IO;
using ChecklistBridge.Core.Configuration;

namespace ChecklistBridge.Installer.Common;

public sealed class InstallerOptions
{
    public InstallerPackageKind PackageKind { get; set; }
    public InstallerOperationMode Mode { get; set; } = InstallerOperationMode.Install;

    public bool Silent { get; set; }
    public string InstallDir { get; set; } = AppPaths.DefaultInstallDir;
    public string UserDataDir { get; set; } = AppPaths.LocalUserRoot;
    public string Language { get; set; } = "ru-RU";

    public bool CreateDesktopShortcut { get; set; } = true;
    public bool CreateStartMenuShortcuts { get; set; } = true;

    public bool InstallWpfClient { get; set; } = true;
    public bool InstallWebService { get; set; }
    public bool InstallOneSSync { get; set; }

    public int WebPort { get; set; } = 5000;
    public bool AllowNetworkAccess { get; set; }

    public string OneSPlatformPath { get; set; } = string.Empty;
    public string OneSInfobasePath { get; set; } = string.Empty;
    public bool UseDemoInfobase { get; set; } = true;
    public string OneSUsername { get; set; } = string.Empty;
    public string OneSPassword { get; set; } = string.Empty;

    public string? ExplicitLogPath { get; set; }
    public bool LaunchAfterInstall { get; set; } = true;

    public static InstallerOptions Parse(string[] args, InstallerPackageKind kind)
    {
        var opts = new InstallerOptions
        {
            PackageKind = kind,
            InstallWebService = kind == InstallerPackageKind.FullSuite,
            InstallOneSSync = kind == InstallerPackageKind.FullSuite
        };

        foreach (string raw in args)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string arg = raw.Trim();

            if (arg.Equals("/S", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("/SILENT", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("/VERYSILENT", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--silent", StringComparison.OrdinalIgnoreCase))
            {
                opts.Silent = true;
                opts.LaunchAfterInstall = false;
                continue;
            }

            if (arg.Equals("/UNINSTALL", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--uninstall", StringComparison.OrdinalIgnoreCase))
            {
                opts.Mode = InstallerOperationMode.Uninstall;
                continue;
            }

            if (arg.Equals("/MODIFY", StringComparison.OrdinalIgnoreCase))
            {
                opts.Mode = InstallerOperationMode.Modify;
                continue;
            }

            if (arg.Equals("/REPAIR", StringComparison.OrdinalIgnoreCase))
            {
                opts.Mode = InstallerOperationMode.Repair;
                continue;
            }

            if (TryGetValue(arg, "/MODE=", out string modeVal))
            {
                opts.Mode = modeVal.ToLowerInvariant() switch
                {
                    "modify" => InstallerOperationMode.Modify,
                    "repair" => InstallerOperationMode.Repair,
                    "uninstall" => InstallerOperationMode.Uninstall,
                    _ => InstallerOperationMode.Install
                };
            }
            else if (TryGetValue(arg, "/DIR=", out string dirVal))
            {
                opts.InstallDir = Path.GetFullPath(dirVal.Trim('"'));
            }
            else if (TryGetValue(arg, "/DATADIR=", out string dataVal))
            {
                opts.UserDataDir = Path.GetFullPath(dataVal.Trim('"'));
            }
            else if (TryGetValue(arg, "/1CPLATFORM=", out string platVal))
            {
                opts.OneSPlatformPath = platVal.Trim('"');
            }
            else if (TryGetValue(arg, "/1CBASE=", out string baseVal))
            {
                opts.OneSInfobasePath = baseVal.Trim('"');
                if (!string.IsNullOrWhiteSpace(opts.OneSInfobasePath))
                    opts.UseDemoInfobase = false;
            }
            else if (TryGetValue(arg, "/1CUSER=", out string userVal))
            {
                opts.OneSUsername = userVal.Trim('"');
            }
            else if (TryGetValue(arg, "/1CPASS=", out string passVal))
            {
                opts.OneSPassword = passVal.Trim('"');
            }
            else if (TryGetValue(arg, "/PORT=", out string portVal) && int.TryParse(portVal, out int port) && port > 0 && port <= 65535)
            {
                opts.WebPort = port;
            }
            else if (TryGetValue(arg, "/NET=", out string netVal))
            {
                opts.AllowNetworkAccess = netVal == "1" || netVal.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
            else if (TryGetValue(arg, "/LOG=", out string logVal))
            {
                opts.ExplicitLogPath = Path.GetFullPath(logVal.Trim('"'));
            }
        }

        return opts;
    }

    private static bool TryGetValue(string arg, string prefix, out string value)
    {
        if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = arg.Substring(prefix.Length);
            return true;
        }
        value = string.Empty;
        return false;
    }
}
