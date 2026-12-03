using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace ChecklistBridge.Core.Configuration;

public sealed class OneSPlatformValidationResult
{
    public bool Exists { get; init; }
    public bool HasExecutable { get; init; }
    public bool HasComConnector { get; init; }
    public bool CanRead { get; init; }
    public bool Is64Bit { get; init; }
    public Version? Version { get; init; }
    public string ExecutablePath { get; init; } = string.Empty;
    public string ComConnectorPath { get; init; } = string.Empty;
    public string PlatformBinDirectory { get; init; } = string.Empty;
    public bool IsValid => Exists && HasExecutable && CanRead && (Version == null || Version >= new Version(8, 3));
    public bool IsRecommendedVersion => Version != null && Version >= new Version(8, 3, 20);
    public string Message { get; init; } = string.Empty;
}

public sealed class OneSInfobaseValidationResult
{
    public bool Exists { get; init; }
    public bool HasDatabaseFile { get; init; }
    public bool CanReadWrite { get; init; }
    public string DatabaseFilePath { get; init; } = string.Empty;
    public bool IsValid => Exists && HasDatabaseFile && CanReadWrite;
    public string Message { get; init; } = string.Empty;
}

/// <summary>
/// Проверка и ручная валидация путей платформы 1С:Предприятие и информационной базы.
/// </summary>
public static class OneSEnvironmentValidator
{
    /// <summary>
    /// Проверяет указанную вручную папку платформы 1С (папку с 1cv8.exe / comcntr.dll или каталог версии 8.3.x).
    /// </summary>
    public static OneSPlatformValidationResult ValidatePlatformDirectory(string? inputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
        {
            return new OneSPlatformValidationResult
            {
                Message = "Путь к платформе 1С не указан. Выберите папку с 1cv8.exe или продолжите в демо-режиме."
            };
        }

        string path = inputPath.Trim().Trim('"');
        if (!Directory.Exists(path))
        {
            return new OneSPlatformValidationResult
            {
                Message = $"Указанная папка не существует: {path}"
            };
        }

        // Пользователь мог выбрать как папку bin, так и корневую папку версии (например 8.3.27.1989)
        string binDir = path;
        string? exe = FindExecutableInDir(binDir);
        if (exe == null)
        {
            string nestedBin = Path.Combine(path, "bin");
            if (Directory.Exists(nestedBin))
            {
                exe = FindExecutableInDir(nestedBin);
                if (exe != null) binDir = nestedBin;
            }
        }

        if (exe == null)
        {
            return new OneSPlatformValidationResult
            {
                Exists = true,
                PlatformBinDirectory = path,
                Message = "В выбранной папке не найден исполняемый файл платформы 1С (1cv8.exe / 1cv8t.exe / 1cv8c.exe)."
            };
        }

        bool canRead = CanReadFile(exe);
        string comDll = Path.Combine(binDir, "comcntr.dll");
        bool hasCom = File.Exists(comDll);
        bool is64Bit = IsPe64Bit(hasCom ? comDll : exe);

        Version? parsedVer = null;
        try
        {
            var fvi = FileVersionInfo.GetVersionInfo(exe);
            if (!string.IsNullOrWhiteSpace(fvi.FileVersion))
            {
                string cleaned = fvi.FileVersion.Split(' ')[0].Replace(',', '.');
                Version.TryParse(cleaned, out parsedVer);
            }
            if (parsedVer == null && fvi.FileMajorPart > 0)
            {
                parsedVer = new Version(fvi.FileMajorPart, fvi.FileMinorPart, fvi.FileBuildPart, fvi.FilePrivatePart);
            }
        }
        catch
        {
        }

        if (!canRead)
        {
            return new OneSPlatformValidationResult
            {
                Exists = true,
                HasExecutable = true,
                HasComConnector = hasCom,
                CanRead = false,
                Is64Bit = is64Bit,
                Version = parsedVer,
                ExecutablePath = exe,
                ComConnectorPath = hasCom ? comDll : string.Empty,
                PlatformBinDirectory = binDir,
                Message = "Нет прав на чтение/запуск исполняемого файла 1С. Проверьте права доступа."
            };
        }

        if (parsedVer != null && parsedVer < new Version(8, 3))
        {
            return new OneSPlatformValidationResult
            {
                Exists = true,
                HasExecutable = true,
                HasComConnector = hasCom,
                CanRead = true,
                Is64Bit = is64Bit,
                Version = parsedVer,
                ExecutablePath = exe,
                ComConnectorPath = hasCom ? comDll : string.Empty,
                PlatformBinDirectory = binDir,
                Message = $"Обнаружена устаревшая версия 1С ({parsedVer}). Требуется платформа 8.3 и выше (рекомендуется 8.3.20+ x64)."
            };
        }

        var notes = new List<string>();
        notes.Add($"Платформа найдена: {parsedVer?.ToString() ?? "8.3"} ({(is64Bit ? "x64" : "x86")})");
        if (!hasCom)
            notes.Add("ВНИМАНИЕ: comcntr.dll не найден — прямая COM-синхронизация службы будет недоступна.");
        else if (!is64Bit)
            notes.Add("ВНИМАНИЕ: выбрана 32-разрядная платформа x86. Для 64-битной службы синхронизации рекомендуется 1С x64 (8.3.20+). Вы можете продолжить без COM-синхронизации.");
        else if (parsedVer != null && parsedVer < new Version(8, 3, 20))
            notes.Add("Рекомендуется версия 8.3.20 или выше.");

        return new OneSPlatformValidationResult
        {
            Exists = true,
            HasExecutable = true,
            HasComConnector = hasCom,
            CanRead = true,
            Is64Bit = is64Bit,
            Version = parsedVer,
            ExecutablePath = exe,
            ComConnectorPath = hasCom ? comDll : string.Empty,
            PlatformBinDirectory = binDir,
            Message = string.Join(" ", notes)
        };
    }

    /// <summary>
    /// Проверяет указанную папку информационной базы 1С (наличие файла 1Cv8.1CD и прав чтения).
    /// </summary>
    public static OneSInfobaseValidationResult ValidateInfobaseDirectory(string? inputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
        {
            return new OneSInfobaseValidationResult
            {
                Message = "Путь к информационной базе 1С не указан."
            };
        }

        string path = inputPath.Trim().Trim('"');
        if (File.Exists(path) && Path.GetFileName(path).Equals("1Cv8.1CD", StringComparison.OrdinalIgnoreCase))
        {
            path = Path.GetDirectoryName(path) ?? path;
        }

        if (!Directory.Exists(path))
        {
            return new OneSInfobaseValidationResult
            {
                Message = $"Папка информационной базы не найдена: {path}"
            };
        }

        string dbFile = Path.Combine(path, "1Cv8.1CD");
        if (!File.Exists(dbFile))
        {
            return new OneSInfobaseValidationResult
            {
                Exists = true,
                Message = "В выбранной папке отсутствует файл информационной базы 1Cv8.1CD."
            };
        }

        bool canRead = CanReadFile(dbFile);
        return new OneSInfobaseValidationResult
        {
            Exists = true,
            HasDatabaseFile = true,
            CanReadWrite = canRead,
            DatabaseFilePath = dbFile,
            Message = canRead
                ? $"Информационная база готова: {dbFile}"
                : "Нет прав доступа к файлу 1Cv8.1CD."
        };
    }

    /// <summary>
    /// Необязательная подсказка из App Paths реестра Windows только для предзаполнения поля.
    /// Не использует жёстко прописанные пользовательские пути.
    /// </summary>
    public static string? SuggestPlatformDirectoryFromRegistry()
    {
        if (!OperatingSystem.IsWindows()) return null;

        string[] regKeys =
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\1cv8.exe",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\1cv8t.exe",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\1cv8.exe",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\1cv8t.exe"
        };

        foreach (string keyPath in regKeys)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(keyPath);
                string? val = key?.GetValue(null) as string;
                if (!string.IsNullOrWhiteSpace(val) && File.Exists(val))
                {
                    return Path.GetDirectoryName(val);
                }
            }
            catch
            {
            }
        }
        return null;
    }

    private static string? FindExecutableInDir(string dir)
    {
        string[] candidates = { "1cv8.exe", "1cv8t.exe", "1cv8c.exe" };
        foreach (string name in candidates)
        {
            string full = Path.Combine(dir, name);
            if (File.Exists(full)) return full;
        }
        return null;
    }

    private static bool CanReadFile(string filePath)
    {
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsPe64Bit(string filePath)
    {
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var br = new BinaryReader(fs);
            if (br.ReadUInt16() != 0x5A4D) return false;
            fs.Seek(0x3C, SeekOrigin.Begin);
            int peOffset = br.ReadInt32();
            fs.Seek(peOffset, SeekOrigin.Begin);
            if (br.ReadUInt32() != 0x00004550) return false;
            ushort machine = br.ReadUInt16();
            return machine == 0x8664 || machine == 0xAA64;
        }
        catch
        {
            return false;
        }
    }
}
