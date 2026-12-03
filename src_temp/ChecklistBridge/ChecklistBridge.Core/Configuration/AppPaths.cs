using System;
using System.IO;

namespace ChecklistBridge.Core.Configuration;

/// <summary>
/// Стандартные каталоги установки, данных, конфигурации и журналов.
/// </summary>
public static class AppPaths
{
    public static string DefaultInstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), AppBranding.TechnicalName);

    public static string ProgramDataRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppBranding.TechnicalName);

    public static string ConfigDir => Path.Combine(ProgramDataRoot, "config");
    public static string DataDir => Path.Combine(ProgramDataRoot, "data");
    public static string LogsDir => Path.Combine(ProgramDataRoot, "logs");

    public static string ServerConfigPath => Path.Combine(ConfigDir, "server-config.json");

    public static string LocalUserRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppBranding.TechnicalName);

    public static string UserSettingsPath => Path.Combine(LocalUserRoot, "user-settings.json");

    public static void EnsureProgramDataStructure()
    {
        Directory.CreateDirectory(ProgramDataRoot);
        Directory.CreateDirectory(ConfigDir);
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(LogsDir);
    }

    public static void EnsureUserLocalStructure()
    {
        Directory.CreateDirectory(LocalUserRoot);
    }
}
