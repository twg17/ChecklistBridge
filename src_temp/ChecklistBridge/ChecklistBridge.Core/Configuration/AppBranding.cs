namespace ChecklistBridge.Core.Configuration;

/// <summary>
/// Единые реквизиты и авторские данные продукта «Редактор бизнес-процессов».
/// </summary>
public static class AppBranding
{
    public const string ProductName = "Редактор бизнес-процессов";
    public const string TechnicalName = "ChecklistBridge";
    public const string DemoLabel = "ДЕМО ВЕРСИЯ";
    public const string ProductTitleWithDemo = "Редактор бизнес-процессов — ДЕМО ВЕРСИЯ";
    public const string ProductVersion = "1.0.0";
    public const string FileVersion = "1.0.0.0";
    public const string DevelopersLine = "Разработчики: Максим, Данил, Григорий";
    public const string RepositoryUrl = "https://github.com/twg17/ChecklistBridge";
    public const string CompanyName = "Максим, Данил, Григорий";
    public const string Copyright = "© 2026 Максим, Данил, Григорий. Все права защищены.";

    public const string WebServiceName = "ChecklistBridgeWeb";
    public const string WebServiceDisplayName = "Редактор бизнес-процессов — Веб-шлюз и синхронизация 1С (ДЕМО ВЕРСИЯ)";
    public const string WebServiceDescription = "Служба веб-интерфейса и двусторонней синхронизации регламентов с 1С (ChecklistBridge). Разработчики: Максим, Данил, Григорий. © 2026 Максим, Данил, Григорий. Все права защищены.";

    public static string BuildLogHeader(string componentTitle)
    {
        return
            "========================================================================\r\n" +
            $" {ProductName} | Версия {ProductVersion}\r\n" +
            $" Компонент: {componentTitle}\r\n" +
            $" Запуск: {DateTime.Now:yyyy-MM-dd HH:mm:ss}\r\n" +
            "========================================================================";
    }
}
