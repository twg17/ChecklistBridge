using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChecklistBridge.Core.Configuration;

/// <summary>
/// Конфигурация веб-шлюза и синхронизации с 1С (%ProgramData%\ChecklistBridge\config\server-config.json).
/// </summary>
public class ServerBridgeConfig
{
    [JsonPropertyName("port")]
    public int Port { get; set; } = 5000;

    [JsonPropertyName("allowNetworkAccess")]
    public bool AllowNetworkAccess { get; set; }

    [JsonPropertyName("listenHost")]
    public string ListenHost { get; set; } = "127.0.0.1";

    [JsonPropertyName("oneSEnabled")]
    public bool OneSEnabled { get; set; } = true;

    [JsonPropertyName("oneSPlatformPath")]
    public string OneSPlatformPath { get; set; } = string.Empty;

    [JsonPropertyName("oneSInfobasePath")]
    public string OneSInfobasePath { get; set; } = string.Empty;

    [JsonPropertyName("useDemoInfobase")]
    public bool UseDemoInfobase { get; set; } = true;

    [JsonPropertyName("oneSUsername")]
    public string OneSUsername { get; set; } = string.Empty;

    [JsonPropertyName("oneSEncryptedPassword")]
    public string OneSEncryptedPassword { get; set; } = string.Empty;

    [JsonPropertyName("oneSApacheUrl")]
    public string OneSApacheUrl { get; set; } = string.Empty;

    [JsonPropertyName("dataDirectory")]
    public string DataDirectory { get; set; } = string.Empty;

    [JsonPropertyName("showLaunchDialog")]
    public bool ShowLaunchDialog { get; set; } = true;

    [JsonIgnore]
    public string EffectiveListenHost => AllowNetworkAccess ? "0.0.0.0" : (string.IsNullOrWhiteSpace(ListenHost) ? "127.0.0.1" : ListenHost);

    public string GetOneSPasswordPlain() => DpapiSecretProtector.Unprotect(OneSEncryptedPassword);

    public void SetOneSPasswordPlain(string? plainPassword) =>
        OneSEncryptedPassword = string.IsNullOrEmpty(plainPassword) ? string.Empty : DpapiSecretProtector.Protect(plainPassword, localMachineScope: true);
}

/// <summary>
/// Пользовательские настройки WPF-клиента (%LocalAppData%\ChecklistBridge\user-settings.json).
/// </summary>
public class ClientUserSettings
{
    [JsonPropertyName("language")]
    public string Language { get; set; } = "ru-RU";

    [JsonPropertyName("serverUrl")]
    public string ServerUrl { get; set; } = "http://127.0.0.1:5000";

    [JsonPropertyName("username")]
    public string Username { get; set; } = string.Empty;

    [JsonPropertyName("encryptedPassword")]
    public string EncryptedPassword { get; set; } = string.Empty;

    [JsonPropertyName("dataFolder")]
    public string DataFolder { get; set; } = string.Empty;

    [JsonPropertyName("firstRunCompleted")]
    public bool FirstRunCompleted { get; set; }

    public string GetPasswordPlain() => DpapiSecretProtector.Unprotect(EncryptedPassword);

    public void SetPasswordPlain(string? plainPassword) =>
        EncryptedPassword = string.IsNullOrEmpty(plainPassword) ? string.Empty : DpapiSecretProtector.Protect(plainPassword, localMachineScope: false);
}

public static class BridgeConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static ServerBridgeConfig LoadServerConfig(string? overridePath = null)
    {
        string path = overridePath ?? AppPaths.ServerConfigPath;
        if (File.Exists(path))
        {
            try
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                var cfg = JsonSerializer.Deserialize<ServerBridgeConfig>(json, JsonOptions);
                if (cfg != null) return cfg;
            }
            catch
            {
                // При повреждённом файле конфигурации возвращаем безопасные настройки по умолчанию
            }
        }
        return new ServerBridgeConfig();
    }

    public static void SaveServerConfig(ServerBridgeConfig config, string? overridePath = null)
    {
        string path = overridePath ?? AppPaths.ServerConfigPath;
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(path, json, new UTF8Encoding(false));
    }

    public static ClientUserSettings LoadClientSettings(string? overridePath = null)
    {
        string path = overridePath ?? AppPaths.UserSettingsPath;
        if (File.Exists(path))
        {
            try
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                var cfg = JsonSerializer.Deserialize<ClientUserSettings>(json, JsonOptions);
                if (cfg != null) return cfg;
            }
            catch
            {
            }
        }
        return new ClientUserSettings();
    }

    public static void SaveClientSettings(ClientUserSettings settings, string? overridePath = null)
    {
        string path = overridePath ?? AppPaths.UserSettingsPath;
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(path, json, new UTF8Encoding(false));
    }
}
