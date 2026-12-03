using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;
using ChecklistBridge.Core.Configuration;
using Microsoft.Win32;

namespace ChecklistBridge.Installer.Common;

/// <summary>
/// Интеграция с Windows: служба, брандмауэр, реестр программ, ярлыки и ACL.
/// </summary>
public static class WindowsIntegrationHelper
{
    public const string FirewallRuleName = "ChecklistBridge Web Gateway (Demo)";

    public static void EnsureProgramDataPermissions(BridgeLogger logger)
    {
        try
        {
            AppPaths.EnsureProgramDataStructure();
            var dirInfo = new DirectoryInfo(AppPaths.ProgramDataRoot);
            var security = dirInfo.GetAccessControl();
            var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            var usersSid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);

            security.AddAccessRule(new FileSystemAccessRule(
                systemSid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(
                adminsSid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(
                usersSid, FileSystemRights.ReadAndExecute,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));

            dirInfo.SetAccessControl(security);
            logger.Info("Настроены права доступа (ACL) на каталог %ProgramData%\\ChecklistBridge.");
        }
        catch (Exception ex)
        {
            logger.Warn($"Не удалось обновить ACL на %ProgramData%\\ChecklistBridge: {ex.Message}");
        }
    }

    public static void StopAndDeleteServiceIfExists(BridgeLogger logger)
    {
        RunSc("stop", AppBranding.WebServiceName, ignoreFailure: true);
        System.Threading.Thread.Sleep(1200);
        int code = RunSc("delete", AppBranding.WebServiceName, ignoreFailure: true);
        if (code == 0)
        {
            logger.Info($"Предыдущая служба {AppBranding.WebServiceName} остановлена и удалена.");
            System.Threading.Thread.Sleep(800);
        }
    }

    public static void InstallAndStartWebService(string webExePath, BridgeLogger logger)
    {
        StopAndDeleteServiceIfExists(logger);

        string binPathArg = $"\"{webExePath}\"";
        int createCode = RunCommand("sc.exe",
            $"create {AppBranding.WebServiceName} binPath= {binPathArg} start= auto DisplayName= \"{AppBranding.WebServiceDisplayName}\" obj= LocalSystem",
            out string createOut);

        if (createCode != 0)
        {
            throw new InvalidOperationException($"Не удалось создать службу {AppBranding.WebServiceName} (код {createCode}): {createOut}");
        }

        RunCommand("sc.exe", $"description {AppBranding.WebServiceName} \"{AppBranding.WebServiceDescription}\"", out _);
        RunCommand("sc.exe", $"failure {AppBranding.WebServiceName} reset= 86400 actions= restart/5000/restart/10000/restart/30000", out _);

        int startCode = RunCommand("sc.exe", $"start {AppBranding.WebServiceName}", out string startOut);
        if (startCode != 0)
        {
            throw new InvalidOperationException($"Служба {AppBranding.WebServiceName} создана, но не запустилась (код {startCode}): {startOut}");
        }

        logger.Info($"Служба Windows {AppBranding.WebServiceName} успешно установлена и запущена.");
    }

    public static void ConfigureFirewallRule(int port, bool allowNetworkAccess, BridgeLogger logger)
    {
        RemoveFirewallRule(logger);
        if (!allowNetworkAccess) return;

        int code = RunCommand("netsh.exe",
            $"advfirewall firewall add rule name=\"{FirewallRuleName}\" dir=in action=allow protocol=TCP localport={port}",
            out string output);
        if (code == 0)
        {
            logger.Info($"Добавлено правило брандмауэра для входящего TCP-порта {port}.");
        }
        else
        {
            logger.Warn($"Не удалось создать правило брандмауэра (код {code}): {output}");
        }
    }

    public static void RemoveFirewallRule(BridgeLogger logger)
    {
        int code = RunCommand("netsh.exe", $"advfirewall firewall delete rule name=\"{FirewallRuleName}\"", out _);
        if (code == 0)
        {
            logger.Info("Удалено правило брандмауэра Windows.");
        }
    }

    public static void RegisterComConnectorIfValid(string platformDir, BridgeLogger logger)
    {
        var check = OneSEnvironmentValidator.ValidatePlatformDirectory(platformDir);
        if (!check.IsValid || !check.HasComConnector || !check.Is64Bit)
        {
            logger.Warn($"Регистрация COM 1С пропущена: {check.Message}");
            return;
        }

        int code = RunCommand("regsvr32.exe", $"/s \"{check.ComConnectorPath}\"", out _);
        if (code == 0)
        {
            logger.Info($"COM-компонент 1С зарегистрирован: {check.ComConnectorPath}");
        }
        else
        {
            logger.Warn($"regsvr32 вернул код {code} для {check.ComConnectorPath}");
        }
    }

    public static void CreateShortcut(string shortcutPath, string targetPath, string arguments, string workingDir, string description, string iconPath)
    {
        string? parent = Path.GetDirectoryName(shortcutPath);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null) return;
        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell == null) return;

        try
        {
            dynamic lnk = shell.CreateShortcut(shortcutPath);
            lnk.TargetPath = targetPath;
            if (!string.IsNullOrEmpty(arguments)) lnk.Arguments = arguments;
            lnk.WorkingDirectory = workingDir;
            lnk.Description = description;
            if (File.Exists(iconPath)) lnk.IconLocation = iconPath;
            lnk.Save();
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
        }
    }

    public static void WriteUninstallRegistryEntry(InstallerOptions opts, string uninstallerExePath, long estimatedSizeKb)
    {
        string keyName = opts.PackageKind == InstallerPackageKind.ClientOnly
            ? SystemRequirementsChecker.ClientUninstallKeyName
            : SystemRequirementsChecker.FullUninstallKeyName;

        string suffix = opts.PackageKind == InstallerPackageKind.ClientOnly
            ? "(Клиент WPF)"
            : "(Полная установка)";

        string displayName = $"{AppBranding.ProductName} — {AppBranding.DemoLabel} {suffix}";
        string iconPath = opts.InstallWpfClient
            ? Path.Combine(opts.InstallDir, "WPF_App", "ChecklistBridge.Wpf.exe")
            : uninstallerExePath;

        using var key = Registry.LocalMachine.CreateSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{keyName}");
        if (key == null) return;

        string kindArg = opts.PackageKind == InstallerPackageKind.ClientOnly ? "client" : "full";
        key.SetValue("DisplayName", displayName);
        key.SetValue("DisplayVersion", AppBranding.ProductVersion);
        key.SetValue("Publisher", AppBranding.TechnicalName);
        key.SetValue("Comments", "ДЕМО ВЕРСИЯ 2026");
        key.SetValue("DisplayIcon", iconPath);
        key.SetValue("InstallLocation", opts.InstallDir);
        key.SetValue("UninstallString", $"\"{uninstallerExePath}\" /MODE=uninstall /KIND={kindArg}");
        key.SetValue("QuietUninstallString", $"\"{uninstallerExePath}\" /S /MODE=uninstall /KIND={kindArg}");
        key.SetValue("EstimatedSize", (int)Math.Max(1024, estimatedSizeKb), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    public static void RemoveUninstallRegistryEntry(InstallerPackageKind kind)
    {
        string keyName = kind == InstallerPackageKind.ClientOnly
            ? SystemRequirementsChecker.ClientUninstallKeyName
            : SystemRequirementsChecker.FullUninstallKeyName;
        try
        {
            Registry.LocalMachine.DeleteSubKeyTree($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{keyName}", throwOnMissingSubKey: false);
        }
        catch
        {
        }
    }

    public static void StopTargetProcesses(BridgeLogger logger)
    {
        foreach (string procName in new[] { "ChecklistBridge.Wpf", "ChecklistBridge.Web" })
        {
            foreach (var proc in Process.GetProcessesByName(procName))
            {
                try
                {
                    logger.Info($"Завершение процесса {proc.ProcessName} (PID {proc.Id})...");
                    proc.CloseMainWindow();
                    if (!proc.WaitForExit(1500)) proc.Kill(entireProcessTree: true);
                }
                catch (Exception ex)
                {
                    logger.Warn($"Не удалось завершить процесс {proc.ProcessName}: {ex.Message}");
                }
            }
        }
    }

    public static async Task<(bool Ok, string Message)> CheckWebHealthAsync(int port)
    {
        string url = $"http://127.0.0.1:{port}/health";
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                var resp = await client.GetAsync(url);
                if (resp.IsSuccessStatusCode)
                {
                    return (true, $"Веб-шлюз отвечает по адресу {url} (HTTP {(int)resp.StatusCode}).");
                }
            }
            catch
            {
            }
            await Task.Delay(500);
        }
        return (false, $"Веб-шлюз не ответил по адресу {url} в течение 5 секунд.");
    }

    private static int RunSc(string verb, string serviceName, bool ignoreFailure)
    {
        int code = RunCommand("sc.exe", $"{verb} {serviceName}", out _);
        return ignoreFailure ? code : code;
    }

    public static int RunCommand(string fileName, string arguments, out string output)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Не удалось запустить {fileName}");
        string stdOut = proc.StandardOutput.ReadToEnd();
        string stdErr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        output = (stdOut + "\n" + stdErr).Trim();
        return proc.ExitCode;
    }
}
