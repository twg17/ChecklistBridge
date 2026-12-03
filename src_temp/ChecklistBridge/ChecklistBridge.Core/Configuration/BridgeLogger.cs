using System;
using System.IO;
using System.Text;

namespace ChecklistBridge.Core.Configuration;

/// <summary>
/// Файловый журнал работы с единой шапкой продукта.
/// </summary>
public sealed class BridgeLogger
{
    private readonly object _sync = new();
    public string LogFilePath { get; }

    public BridgeLogger(string componentName, string? explicitLogPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitLogPath))
        {
            LogFilePath = Path.GetFullPath(explicitLogPath);
        }
        else
        {
            AppPaths.EnsureProgramDataStructure();
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            LogFilePath = Path.Combine(AppPaths.LogsDir, $"{componentName}-{stamp}.log");
        }

        string? dir = Path.GetDirectoryName(LogFilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        if (!File.Exists(LogFilePath) || new FileInfo(LogFilePath).Length == 0)
        {
            WriteRaw(AppBranding.BuildLogHeader(componentName) + "\r\n");
        }
    }

    public void Info(string message) => WriteLine("ИНФО", message);
    public void Warn(string message) => WriteLine("ПРЕДУПРЕЖДЕНИЕ", message);
    public void Error(string message, Exception? ex = null)
    {
        string text = ex == null ? message : $"{message} | Исключение: {ex.GetType().Name}: {ex.Message}";
        WriteLine("ОШИБКА", text);
    }

    private void WriteLine(string level, string message)
    {
        string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}\r\n";
        WriteRaw(line);
    }

    private void WriteRaw(string text)
    {
        lock (_sync)
        {
            File.AppendAllText(LogFilePath, text, Encoding.UTF8);
        }
    }
}
