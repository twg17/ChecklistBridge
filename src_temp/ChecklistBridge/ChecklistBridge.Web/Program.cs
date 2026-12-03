using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using ChecklistBridge.Core.Configuration;
using ChecklistBridge.Core.Models;

AppPaths.EnsureProgramDataStructure();
var serverConfig = BridgeConfigStore.LoadServerConfig();

bool noSetupArg = args.Any(a =>
    a.Equals("--service", StringComparison.OrdinalIgnoreCase) ||
    a.Equals("--no-setup", StringComparison.OrdinalIgnoreCase));
bool noBrowserArg = args.Any(a => a.Equals("--no-browser", StringComparison.OrdinalIgnoreCase));
bool forceSetupArg = args.Any(a => a.Equals("--setup", StringComparison.OrdinalIgnoreCase));
bool skipByEnv = string.Equals(Environment.GetEnvironmentVariable("CHECKLISTBRIDGE_NO_SETUP"), "1", StringComparison.Ordinal);
bool isWindowsService = OperatingSystem.IsWindows() && WindowsServiceHelpers.IsWindowsService();
bool openBrowserAfterStart = false;

if (OperatingSystem.IsWindows() &&
    Environment.UserInteractive &&
    !isWindowsService &&
    !noSetupArg &&
    !skipByEnv &&
    (forceSetupArg || serverConfig.ShowLaunchDialog))
{
    ConsoleWindowHelper.Hide();
    bool confirmed = ConsoleWindowHelper.ShowStartupDialog(serverConfig, out openBrowserAfterStart);
    if (!confirmed)
    {
        return;
    }
    ConsoleWindowHelper.Show();
}

var logger = new BridgeLogger("ChecklistBridgeWeb");
logger.Info("Инициализация веб-шлюза и службы синхронизации 1С...");

string[] hostArgs = args
    .Where(a => !a.Equals("--setup", StringComparison.OrdinalIgnoreCase) &&
                !a.Equals("--no-setup", StringComparison.OrdinalIgnoreCase) &&
                !a.Equals("--no-browser", StringComparison.OrdinalIgnoreCase))
    .ToArray();

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = hostArgs,
    ContentRootPath = AppDomain.CurrentDomain.BaseDirectory
});

builder.Host.UseWindowsService(options =>
{
    options.ServiceName = AppBranding.WebServiceName;
});

int listenPort = serverConfig.Port > 0 && serverConfig.Port <= 65535 ? serverConfig.Port : 5000;
string listenHost = serverConfig.EffectiveListenHost;
string listenUrl = $"http://{listenHost}:{listenPort}";
builder.WebHost.UseUrls(listenUrl);

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

var app = builder.Build();

app.UseCors();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        ctx.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
        ctx.Context.Response.Headers.Pragma = "no-cache";
        ctx.Context.Response.Headers.Expires = "0";
    }
});

// Пути хранения рабочих данных (%ProgramData%\ChecklistBridge\data)
var baseDir = AppDomain.CurrentDomain.BaseDirectory;
var dataDir = !string.IsNullOrWhiteSpace(serverConfig.DataDirectory)
    ? serverConfig.DataDirectory
    : AppPaths.DataDir;
Directory.CreateDirectory(dataDir);

var templatesFile = Path.Combine(dataDir, "templates.json");
var tasksFile = Path.Combine(dataDir, "tasks.json");

// Переносим стартовые демо-файлы из каталога установки, если рабочий каталог данных ещё пуст
string legacyDataDir = Path.Combine(baseDir, "data");
if (!File.Exists(templatesFile) && File.Exists(Path.Combine(legacyDataDir, "templates.json")))
{
    File.Copy(Path.Combine(legacyDataDir, "templates.json"), templatesFile, overwrite: false);
}
if (!File.Exists(tasksFile) && File.Exists(Path.Combine(legacyDataDir, "tasks.json")))
{
    File.Copy(Path.Combine(legacyDataDir, "tasks.json"), tasksFile, overwrite: false);
}

var jsonOptions = new JsonSerializerOptions
{
    PropertyNameCaseInsensitive = true,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
};

// 1. Конфигурация подключения к 1С: HTTP-сервис (если настроен) + прямой COM-мост
var apacheBaseUrl = string.Empty;
var oneSUser = string.Empty;
var oneSPass = string.Empty;
var apacheClient = new HttpClient { Timeout = TimeSpan.FromMilliseconds(1200) };
apacheClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

void ApplyOneSConnectionCredentials()
{
    apacheBaseUrl = serverConfig.OneSEnabled
        ? (serverConfig.OneSApacheUrl ?? string.Empty).Trim().TrimEnd('/')
        : string.Empty;
    oneSUser = serverConfig.OneSUsername ?? string.Empty;
    oneSPass = serverConfig.GetOneSPasswordPlain();

    if (!string.IsNullOrEmpty(oneSUser))
    {
        var authBytes = Encoding.UTF8.GetBytes($"{oneSUser}:{oneSPass}");
        apacheClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(authBytes));
    }
    else
    {
        apacheClient.DefaultRequestHeaders.Authorization = null;
    }
}

ApplyOneSConnectionCredentials();

DateTime lastApacheFailUtc = DateTime.MinValue;
var comBridge = new ChecklistBridge.Web.OneSComBridge();

async Task<(bool Reachable, bool Success, HttpStatusCode StatusCode, string Body)> SendToApacheAsync(
    HttpMethod method, string relativePath, object? payload = null, bool bypassCooldown = false)
{
    if (!serverConfig.OneSEnabled || string.IsNullOrWhiteSpace(apacheBaseUrl))
    {
        return (false, false, 0, "");
    }
    if (!bypassCooldown && (DateTime.UtcNow - lastApacheFailUtc).TotalSeconds < 5)
    {
        return (false, false, 0, "");
    }

    var url = $"{apacheBaseUrl}/{relativePath.TrimStart('/')}";
    try
    {
        using var req = new HttpRequestMessage(method, url);
        if (payload != null)
        {
            var json = JsonSerializer.Serialize(payload, jsonOptions);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }
        using var resp = await apacheClient.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        return (true, resp.IsSuccessStatusCode, resp.StatusCode, body);
    }
    catch
    {
        lastApacheFailUtc = DateTime.UtcNow;
        return (false, false, 0, "");
    }
}

_ = Task.Run(async () =>
{
    if (!serverConfig.OneSEnabled)
    {
        logger.Info("Синхронизация с 1С отключена в настройках (работа без 1С).");
        return;
    }

    if (!string.IsNullOrWhiteSpace(apacheBaseUrl))
    {
        var probe = await SendToApacheAsync(HttpMethod.Get, "checklists", bypassCooldown: true);
        if (probe.Reachable && probe.Success)
        {
            logger.Info($"HTTP-сервис 1С активен: {apacheBaseUrl}");
        }
        else
        {
            logger.Warn($"HTTP-сервис 1С недоступен ({apacheBaseUrl}), выполняется попытка подключения по COM...");
        }
    }

    if (OperatingSystem.IsWindows())
    {
        bool ok = comBridge.TryConnect(
            serverConfig.OneSInfobasePath,
            oneSUser,
            oneSPass,
            baseDir,
            serverConfig.OneSPlatformPath,
            serverConfig.UseDemoInfobase);
        if (ok)
        {
            logger.Info($"Подключено к базе 1С через COM: {comBridge.ConnectedInfobasePath}");
        }
        else
        {
            logger.Warn($"Автономный режим (демо): {comBridge.LastError ?? "1С не подключена"}");
        }
    }
});

// 2. Инициализация локального хранилища шаблонов (если пусто или нет 1С)
List<ChecklistTemplate> LoadTemplates()
{
    lock (templatesFile)
    {
        if (File.Exists(templatesFile))
        {
            try
            {
                var content = File.ReadAllText(templatesFile);
                var items = JsonSerializer.Deserialize<List<ChecklistTemplate>>(content, jsonOptions);
                if (items != null && items.Count > 0) return items;
            }
            catch {}
        }

        // Базовые схемы по умолчанию
        var defaults = new List<ChecklistTemplate>
        {
            new ChecklistTemplate
            {
                Id = "f65c62d6-d9b3-11f1-8b54-9ca2f419a322",
                Code = "000000005",
                Description = "Войти",
                Items = new List<ChecklistItem>
                {
                    new ChecklistItem { LineNumber = 1, TaskDescription = "Старт процесса", ShapeType = "Start", X = 220, Y = 40, NextStep = 2 },
                    new ChecklistItem { LineNumber = 2, TaskDescription = "Проверка параметров", ShapeType = "Condition", X = 220, Y = 150, NextStep = 3, NextStep2 = "2" },
                    new ChecklistItem { LineNumber = 3, TaskDescription = "далее", ShapeType = "Activity", Role = "Исполнитель", X = 220, Y = 260, NextStep = 4 },
                    new ChecklistItem { LineNumber = 4, TaskDescription = "Новый шаг 4", ShapeType = "Condition", X = 220, Y = 370, NextStep = 5, NextStep2 = "1" },
                    new ChecklistItem { LineNumber = 5, TaskDescription = "в магазин", ShapeType = "Activity", Role = "Исполнитель", X = 220, Y = 480, NextStep = 6 },
                    new ChecklistItem { LineNumber = 6, TaskDescription = "Завершить работу", ShapeType = "Finish", X = 220, Y = 590, NextStep = 0 }
                }
            },
            new ChecklistTemplate
            {
                Id = "cf12dde1-d478-11f1-b592-74563c97cb7d",
                Code = "000000002",
                Description = "План релиза игры",
                Items = new List<ChecklistItem>
                {
                    new ChecklistItem { LineNumber = 1, TaskDescription = "Сборка релизного билда", ShapeType = "Start", X = 220, Y = 40, NextStep = 2 },
                    new ChecklistItem { LineNumber = 2, TaskDescription = "Тестирование графики", ShapeType = "Activity", Role = "Исполнитель", X = 220, Y = 150, NextStep = 3 },
                    new ChecklistItem { LineNumber = 3, TaskDescription = "Публикация в Steam", ShapeType = "Finish", X = 220, Y = 260, NextStep = 0 }
                }
            },
            new ChecklistTemplate
            {
                Id = "1d87855b-2ab9-11f1-b3ab-74563c97cb7d",
                Code = "000000001",
                Description = "Тестовый регламент",
                Items = new List<ChecklistItem>
                {
                    new ChecklistItem { LineNumber = 1, TaskDescription = "Стартовый этап", ShapeType = "Start", X = 220, Y = 40, NextStep = 2 },
                    new ChecklistItem { LineNumber = 2, TaskDescription = "Финальный этап", ShapeType = "Finish", X = 220, Y = 150, NextStep = 0 }
                }
            },
            new ChecklistTemplate
            {
                Id = "sample-adaptation-01",
                Code = "000000008",
                Description = "Регламент ввода нового сотрудника",
                Items = new List<ChecklistItem>
                {
                    new ChecklistItem { LineNumber = 1, TaskDescription = "Старт процесса адаптации", ShapeType = "Start", X = 220, Y = 40, NextStep = 2 },
                    new ChecklistItem { LineNumber = 2, TaskDescription = "Проверка наличия рабочего места и ПК", ShapeType = "Condition", X = 220, Y = 150, NextStep = 3, NextStep2 = "1" },
                    new ChecklistItem { LineNumber = 3, TaskDescription = "Оформление документов в отделе кадров", ShapeType = "Activity", Role = "HR / Кадры", X = 220, Y = 260, NextStep = 4 },
                    new ChecklistItem { LineNumber = 4, TaskDescription = "Выдача доступов к корпоративной почте и 1С", ShapeType = "Activity", Role = "IT отдел", X = 220, Y = 370, NextStep = 5 },
                    new ChecklistItem { LineNumber = 5, TaskDescription = "Завершение адаптации", ShapeType = "Finish", X = 220, Y = 480, NextStep = 0 }
                }
            }
        };

        SaveTemplates(defaults);
        return defaults;
    }
}

void SaveTemplates(List<ChecklistTemplate> list)
{
    lock (templatesFile)
    {
        var json = JsonSerializer.Serialize(list, jsonOptions);
        File.WriteAllText(templatesFile, json);
    }
}

List<ChecklistTask> LoadTasks()
{
    lock (tasksFile)
    {
        if (File.Exists(tasksFile))
        {
            try
            {
                var content = File.ReadAllText(tasksFile);
                var items = JsonSerializer.Deserialize<List<ChecklistTask>>(content, jsonOptions);
                if (items != null) return items;
            }
            catch {}
        }

        var tpls = LoadTemplates();
        var defaults = new List<ChecklistTask>();
        if (tpls.Count > 0)
        {
            var t = tpls[0];
            defaults.Add(new ChecklistTask
            {
                Id = Guid.NewGuid().ToString(),
                Number = "000000001",
                Description = $"Выполнение: {t.Description}",
                Completed = false,
                ConditionResult = false,
                ChecklistTemplate = new TemplateReference { Id = t.Id, Description = t.Description },
                Checklist = t.Items.Select(it => new ChecklistTaskItem
                {
                    LineNumber = it.LineNumber,
                    TaskDescription = it.TaskDescription,
                    ShapeType = it.ShapeType,
                    Comment = "",
                    Completed = false
                }).ToList()
            });
        }
        SaveTasks(defaults);
        return defaults;
    }
}

void SaveTasks(List<ChecklistTask> list)
{
    lock (tasksFile)
    {
        var json = JsonSerializer.Serialize(list, jsonOptions);
        File.WriteAllText(tasksFile, json);
    }
}

// 3. API ЭНДПОИНТЫ: общие для Web (/api) и WPF (/hs/taskchecklist-api)
// При доступности HTTP-сервиса 1С синхронизирует напрямую с 1С и обновляет локальный кэш.

void MergeTaskExtras(ChecklistTask target, ChecklistTask? local)
{
    if (local == null) return;
    if (string.IsNullOrWhiteSpace(target.ResultNote) && !string.IsNullOrWhiteSpace(local.ResultNote))
    {
        target.ResultNote = local.ResultNote;
    }
    if (local.Completed && !target.Completed)
    {
        target.Completed = true;
    }
    foreach (var lItem in local.Checklist)
    {
        var match = target.Checklist.FirstOrDefault(i => i.LineNumber == lItem.LineNumber);
        if (match != null)
        {
            if (string.IsNullOrWhiteSpace(match.Comment) && !string.IsNullOrWhiteSpace(lItem.Comment))
                match.Comment = lItem.Comment;
        }
        else
        {
            target.Checklist.Add(lItem);
        }
    }
}

// Получить все шаблоны
async Task<IResult> GetChecklistsAsync()
{
    var remote = await SendToApacheAsync(HttpMethod.Get, "checklists");
    if (remote.Reachable && remote.Success)
    {
        try
        {
            var list = JsonSerializer.Deserialize<List<ChecklistTemplate>>(remote.Body, jsonOptions);
            if (list != null)
            {
                SaveTemplates(list);
                return Results.Ok(list);
            }
        }
        catch {}
    }
    if (OperatingSystem.IsWindows() && comBridge.IsConnected)
    {
        var comList = comBridge.GetTemplates();
        if (comList != null)
        {
            SaveTemplates(comList);
            return Results.Ok(comList);
        }
    }
    return Results.Ok(LoadTemplates());
}
app.MapGet("/api/checklists", GetChecklistsAsync);
app.MapGet("/hs/taskchecklist-api/checklists", GetChecklistsAsync);

// Получить один шаблон по ID
async Task<IResult> GetChecklistByIdAsync(string id)
{
    var remote = await SendToApacheAsync(HttpMethod.Get, $"checklists/{Uri.EscapeDataString(id)}");
    if (remote.Reachable && remote.Success)
    {
        try
        {
            var item = JsonSerializer.Deserialize<ChecklistTemplate>(remote.Body, jsonOptions);
            if (item != null) return Results.Ok(item);
        }
        catch {}
    }
    if (OperatingSystem.IsWindows() && comBridge.IsConnected)
    {
        var comItem = comBridge.GetTemplateById(id);
        if (comItem != null) return Results.Ok(comItem);
    }

    var list = LoadTemplates();
    var found = list.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals(t.Code, id, StringComparison.OrdinalIgnoreCase));
    return found != null ? Results.Ok(found) : Results.NotFound();
}
app.MapGet("/api/checklists/{id}", GetChecklistByIdAsync);
app.MapGet("/hs/taskchecklist-api/checklists/{id}", GetChecklistByIdAsync);

List<ChecklistItem> MapDtosToItems(IEnumerable<ChecklistItemDto>? dtos) =>
    dtos?.Select((dto, i) => new ChecklistItem
    {
        LineNumber = dto.LineNumber > 0 ? dto.LineNumber : i + 1,
        TaskDescription = dto.TaskDescription,
        Role = dto.Role ?? "",
        ShapeType = dto.ShapeType,
        X = dto.X,
        Y = dto.Y,
        NextStep = dto.NextStep,
        NextStep2 = dto.NextStep2 ?? "",
        NextStep3 = dto.NextStep3 ?? "",
        NextStep4 = dto.NextStep4 ?? ""
    }).ToList() ?? new List<ChecklistItem>();

// Создать новый шаблон
async Task<IResult> CreateChecklistAsync(CreateChecklistRequest req)
{
    var remote = await SendToApacheAsync(HttpMethod.Post, "checklists", req);
    if (remote.Reachable && remote.Success)
    {
        try
        {
            var createdRemote = JsonSerializer.Deserialize<ChecklistTemplate>(remote.Body, jsonOptions);
            if (createdRemote != null)
            {
                var cache = LoadTemplates();
                cache.RemoveAll(t => string.Equals(t.Id, createdRemote.Id, StringComparison.OrdinalIgnoreCase));
                cache.Add(createdRemote);
                SaveTemplates(cache);
                Console.WriteLine($"[1C Sync] Создан шаблон в 1С: «{createdRemote.Description}»");
                return Results.Created($"/api/checklists/{createdRemote.Id}", createdRemote);
            }
        }
        catch {}
    }
    if (OperatingSystem.IsWindows() && comBridge.IsConnected)
    {
        var createdCom = comBridge.CreateTemplate(req);
        if (createdCom != null)
        {
            var cache = LoadTemplates();
            cache.RemoveAll(t => string.Equals(t.Id, createdCom.Id, StringComparison.OrdinalIgnoreCase));
            cache.Add(createdCom);
            SaveTemplates(cache);
            Console.WriteLine($"[1C COM] Создан шаблон в 1С: «{createdCom.Description}»");
            return Results.Created($"/api/checklists/{createdCom.Id}", createdCom);
        }
    }

    var list = LoadTemplates();
    var newId = Guid.NewGuid().ToString();
    var newCode = (list.Count + 1).ToString("D9");
    var newTemplate = new ChecklistTemplate
    {
        Id = newId,
        Code = newCode,
        Description = req.Description,
        Items = MapDtosToItems(req.Items)
    };

    list.Add(newTemplate);
    SaveTemplates(list);
    Console.WriteLine($"[API] Создан новый шаблон: «{newTemplate.Description}» (Код: {newTemplate.Code})");
    return Results.Created($"/api/checklists/{newId}", newTemplate);
}
app.MapPost("/api/checklists", CreateChecklistAsync);
app.MapPost("/hs/taskchecklist-api/checklists", CreateChecklistAsync);

// Обновить существующий шаблон (перетаскивание блоков, изменение связей)
async Task<IResult> UpdateChecklistAsync(string id, UpdateChecklistRequest req)
{
    var remote = await SendToApacheAsync(HttpMethod.Post, $"checklists/{Uri.EscapeDataString(id)}", req);
    if (remote.Reachable && remote.StatusCode == HttpStatusCode.MethodNotAllowed)
    {
        remote = await SendToApacheAsync(HttpMethod.Put, $"checklists/{Uri.EscapeDataString(id)}", req);
    }

    if (remote.Reachable && remote.Success)
    {
        try
        {
            var updatedRemote = JsonSerializer.Deserialize<ChecklistTemplate>(remote.Body, jsonOptions);
            if (updatedRemote != null)
            {
                var cache = LoadTemplates();
                var idx = cache.FindIndex(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase) ||
                                               string.Equals(t.Id, updatedRemote.Id, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0) cache[idx] = updatedRemote;
                else cache.Add(updatedRemote);
                SaveTemplates(cache);
                Console.WriteLine($"[1C Sync] Шаблон обновлен в 1С: «{updatedRemote.Description}»");
                return Results.Ok(updatedRemote);
            }
        }
        catch {}
    }
    if (OperatingSystem.IsWindows() && comBridge.IsConnected)
    {
        var updatedCom = comBridge.UpdateTemplate(id, req);
        if (updatedCom != null)
        {
            var cache = LoadTemplates();
            var idx = cache.FindIndex(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase) ||
                                           string.Equals(t.Id, updatedCom.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) cache[idx] = updatedCom;
            else cache.Add(updatedCom);
            SaveTemplates(cache);
            Console.WriteLine($"[1C COM] Шаблон обновлен в 1С: «{updatedCom.Description}»");
            return Results.Ok(updatedCom);
        }
    }

    var list = LoadTemplates();
    var target = list.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase) ||
                                          string.Equals(t.Code, id, StringComparison.OrdinalIgnoreCase));
    if (target == null) return Results.NotFound();

    if (!string.IsNullOrWhiteSpace(req.Description))
    {
        target.Description = req.Description;
    }

    if (req.Items != null)
    {
        target.Items = MapDtosToItems(req.Items);
    }

    SaveTemplates(list);
    Console.WriteLine($"[API] Шаблон обновлен: «{target.Description}» (блоков: {target.Items.Count})");
    return Results.Ok(target);
}
app.MapPut("/api/checklists/{id}", UpdateChecklistAsync);
app.MapPost("/api/checklists/{id}", UpdateChecklistAsync);
app.MapPut("/hs/taskchecklist-api/checklists/{id}", UpdateChecklistAsync);
app.MapPost("/hs/taskchecklist-api/checklists/{id}", UpdateChecklistAsync);

// Удалить шаблон
async Task<IResult> DeleteChecklistAsync(string id)
{
    var remote = await SendToApacheAsync(HttpMethod.Delete, $"checklists/{Uri.EscapeDataString(id)}");
    var comOk = OperatingSystem.IsWindows() && comBridge.IsConnected && comBridge.DeleteTemplate(id);
    var list = LoadTemplates();
    var removed = list.RemoveAll(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(t.Code, id, StringComparison.OrdinalIgnoreCase));
    if (removed > 0) SaveTemplates(list);

    if ((remote.Reachable && remote.Success) || comOk)
    {
        Console.WriteLine($"[1C Sync] Шаблон {id} удален в 1С");
        return Results.Ok(new { success = true });
    }
    return removed > 0 ? Results.Ok(new { success = true }) : Results.NotFound();
}
app.MapDelete("/api/checklists/{id}", DeleteChecklistAsync);
app.MapDelete("/hs/taskchecklist-api/checklists/{id}", DeleteChecklistAsync);

// Получить все задачи
async Task<IResult> GetTasksAsync()
{
    var localTasks = LoadTasks();
    var remote = await SendToApacheAsync(HttpMethod.Get, "tasks");
    List<ChecklistTask>? oneSList = null;
    if (remote.Reachable && remote.Success)
    {
        try { oneSList = JsonSerializer.Deserialize<List<ChecklistTask>>(remote.Body, jsonOptions); } catch {}
    }
    if (oneSList == null && OperatingSystem.IsWindows() && comBridge.IsConnected)
    {
        oneSList = comBridge.GetTasks();
    }

    if (oneSList != null)
    {
        foreach (var rt in oneSList)
        {
            var localMatch = localTasks.FirstOrDefault(l => string.Equals(l.Id, rt.Id, StringComparison.OrdinalIgnoreCase) ||
                                                            (!string.IsNullOrWhiteSpace(rt.Number) && string.Equals(l.Number, rt.Number, StringComparison.OrdinalIgnoreCase)));
            MergeTaskExtras(rt, localMatch);
        }
        foreach (var lt in localTasks)
        {
            if (lt.ChecklistTemplate?.Id == "custom" &&
                !oneSList.Any(rt => string.Equals(rt.Id, lt.Id, StringComparison.OrdinalIgnoreCase)))
            {
                oneSList.Insert(0, lt);
            }
        }
        SaveTasks(oneSList);
        return Results.Ok(oneSList);
    }
    return Results.Ok(localTasks);
}
app.MapGet("/api/tasks", GetTasksAsync);
app.MapGet("/hs/taskchecklist-api/tasks", GetTasksAsync);

// Получить задачу по ID
async Task<IResult> GetTaskByIdAsync(string id)
{
    var localTasks = LoadTasks();
    var localFound = localTasks.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase) ||
                                                    string.Equals(t.Number, id, StringComparison.OrdinalIgnoreCase));

    ChecklistTask? oneSTask = null;
    var remote = await SendToApacheAsync(HttpMethod.Get, $"tasks/{Uri.EscapeDataString(id)}");
    if (remote.Reachable && remote.Success)
    {
        try { oneSTask = JsonSerializer.Deserialize<ChecklistTask>(remote.Body, jsonOptions); } catch {}
    }
    if (oneSTask == null && OperatingSystem.IsWindows() && comBridge.IsConnected)
    {
        oneSTask = comBridge.GetTaskById(id);
    }

    if (oneSTask != null)
    {
        MergeTaskExtras(oneSTask, localFound);
        return Results.Ok(oneSTask);
    }

    return localFound != null ? Results.Ok(localFound) : Results.NotFound();
}
app.MapGet("/api/tasks/{id}", GetTaskByIdAsync);
app.MapGet("/hs/taskchecklist-api/tasks/{id}", GetTaskByIdAsync);

// Создать новую задачу
async Task<IResult> CreateTaskAsync(CreateTaskRequest req)
{
    var tasks = LoadTasks();

    if (!string.IsNullOrWhiteSpace(req.TemplateId) && (req.CustomItems == null || req.CustomItems.Count == 0))
    {
        var remote = await SendToApacheAsync(HttpMethod.Post, "tasks", new { description = req.Description, templateId = req.TemplateId });
        if (remote.Reachable && remote.Success)
        {
            try
            {
                var createdRemote = JsonSerializer.Deserialize<ChecklistTask>(remote.Body, jsonOptions);
                if (createdRemote != null)
                {
                    if (!string.IsNullOrWhiteSpace(req.ResultNote)) createdRemote.ResultNote = req.ResultNote;
                    tasks.RemoveAll(t => string.Equals(t.Id, createdRemote.Id, StringComparison.OrdinalIgnoreCase));
                    tasks.Insert(0, createdRemote);
                    SaveTasks(tasks);
                    Console.WriteLine($"[1C Sync] Создана задача в 1С: «{createdRemote.Description}»");
                    return Results.Created($"/api/tasks/{createdRemote.Id}", createdRemote);
                }
            }
            catch {}
        }
    }

    if (OperatingSystem.IsWindows() && comBridge.IsConnected)
    {
        var createdCom = comBridge.CreateTask(req);
        if (createdCom != null)
        {
            tasks.RemoveAll(t => string.Equals(t.Id, createdCom.Id, StringComparison.OrdinalIgnoreCase));
            tasks.Insert(0, createdCom);
            SaveTasks(tasks);
            Console.WriteLine($"[1C COM] Создана задача в 1С: «{createdCom.Description}»");
            return Results.Created($"/api/tasks/{createdCom.Id}", createdCom);
        }
    }

    var tpls = LoadTemplates();
    var tpl = !string.IsNullOrWhiteSpace(req.TemplateId)
        ? tpls.FirstOrDefault(t => string.Equals(t.Id, req.TemplateId, StringComparison.OrdinalIgnoreCase))
        : null;

    var checklistItems = new List<ChecklistTaskItem>();
    if (req.CustomItems != null && req.CustomItems.Count > 0)
    {
        for (int i = 0; i < req.CustomItems.Count; i++)
        {
            var txt = req.CustomItems[i]?.Trim();
            if (string.IsNullOrWhiteSpace(txt)) continue;
            checklistItems.Add(new ChecklistTaskItem
            {
                LineNumber = checklistItems.Count + 1,
                TaskDescription = txt,
                ShapeType = "Activity",
                Comment = "",
                Completed = false
            });
        }
    }
    else if (tpl != null)
    {
        checklistItems = tpl.Items.Select(it => new ChecklistTaskItem
        {
            LineNumber = it.LineNumber,
            TaskDescription = it.TaskDescription,
            ShapeType = it.ShapeType,
            Comment = "",
            Completed = false
        }).ToList();
    }

    int maxNum = 0;
    foreach (var t in tasks)
    {
        if (int.TryParse(t.Number, out int n) && n > maxNum) maxNum = n;
    }

    var newTask = new ChecklistTask
    {
        Id = Guid.NewGuid().ToString(),
        Number = (maxNum + 1).ToString("D9"),
        Description = string.IsNullOrWhiteSpace(req.Description) ? "Новая задача" : req.Description.Trim(),
        Completed = false,
        ConditionResult = false,
        ResultNote = req.ResultNote ?? "",
        ChecklistTemplate = tpl != null
            ? new TemplateReference { Id = tpl.Id, Description = tpl.Description }
            : new TemplateReference { Id = "custom", Description = "Произвольная задача" },
        Checklist = checklistItems
    };

    tasks.Insert(0, newTask);
    SaveTasks(tasks);
    Console.WriteLine($"[API] Создана задача: «{newTask.Description}» (пунктов: {newTask.Checklist.Count})");
    return Results.Created($"/api/tasks/{newTask.Id}", newTask);
}
app.MapPost("/api/tasks", CreateTaskAsync);
app.MapPost("/hs/taskchecklist-api/tasks", CreateTaskAsync);

// Обновить статус выполнения задачи, ответы и комментарии
async Task<IResult> UpdateTaskAsync(string id, UpdateTaskRequest req)
{
    var tasks = LoadTasks();
    var task = tasks.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals(t.Number, id, StringComparison.OrdinalIgnoreCase));

    ChecklistTask? remoteTask = null;
    if (task == null || task.ChecklistTemplate?.Id != "custom")
    {
        var remote = await SendToApacheAsync(HttpMethod.Post, $"tasks/{Uri.EscapeDataString(id)}", req);
        if (remote.Reachable && remote.Success)
        {
            try { remoteTask = JsonSerializer.Deserialize<ChecklistTask>(remote.Body, jsonOptions); } catch {}
            Console.WriteLine($"[1C Sync] Задача {id} обновлена в 1С (Apache)");
        }
        else if (OperatingSystem.IsWindows() && comBridge.IsConnected)
        {
            var comUpd = comBridge.UpdateTask(id, req);
            if (comUpd != null)
            {
                remoteTask = comUpd;
                Console.WriteLine($"[1C COM] Задача {id} обновлена в 1С (COM)");
            }
        }
    }

    if (task == null && remoteTask != null)
    {
        task = remoteTask;
        tasks.Insert(0, task);
    }

    if (task == null) return Results.NotFound();

    if (req.ConditionResult.HasValue)
    {
        task.ConditionResult = req.ConditionResult.Value;
    }
    if (req.ResultNote != null)
    {
        task.ResultNote = req.ResultNote;
    }
    if (!string.IsNullOrWhiteSpace(req.AddStepDescription))
    {
        int nextLine = task.Checklist.Count > 0 ? task.Checklist.Max(i => i.LineNumber) + 1 : 1;
        task.Checklist.Add(new ChecklistTaskItem
        {
            LineNumber = nextLine,
            TaskDescription = req.AddStepDescription.Trim(),
            ShapeType = "Activity",
            Comment = "",
            Completed = false
        });
    }
    if (req.Checklist != null)
    {
        foreach (var item in req.Checklist)
        {
            var match = task.Checklist.FirstOrDefault(i => i.LineNumber == item.LineNumber);
            if (match != null)
            {
                if (item.Completed.HasValue) match.Completed = item.Completed.Value;
                if (item.Comment != null) match.Comment = item.Comment;
                if (!string.IsNullOrWhiteSpace(item.TaskDescription)) match.TaskDescription = item.TaskDescription;
            }
        }
    }

    if (req.Completed.HasValue)
    {
        task.Completed = req.Completed.Value;
    }
    else if (req.Checklist != null && task.Checklist.Count > 0 && req.AddStepDescription == null)
    {
        task.Completed = task.Checklist.All(i => i.Completed);
    }

    SaveTasks(tasks);
    Console.WriteLine($"[API] Задача {task.Number} обновлена (Завершена: {task.Completed})");
    return Results.Ok(task);
}
app.MapPost("/api/tasks/{id}", UpdateTaskAsync);
app.MapPatch("/api/tasks/{id}", UpdateTaskAsync);
app.MapPut("/api/tasks/{id}", UpdateTaskAsync);
app.MapPost("/hs/taskchecklist-api/tasks/{id}", UpdateTaskAsync);
app.MapPatch("/hs/taskchecklist-api/tasks/{id}", UpdateTaskAsync);
app.MapPut("/hs/taskchecklist-api/tasks/{id}", UpdateTaskAsync);

// Удалить задачу
async Task<IResult> DeleteTaskAsync(string id)
{
    await SendToApacheAsync(HttpMethod.Delete, $"tasks/{Uri.EscapeDataString(id)}");
    var comOk = OperatingSystem.IsWindows() && comBridge.IsConnected && comBridge.DeleteTask(id);
    var tasks = LoadTasks();
    var removed = tasks.RemoveAll(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase) ||
                                       string.Equals(t.Number, id, StringComparison.OrdinalIgnoreCase));
    if (removed > 0)
    {
        SaveTasks(tasks);
        return Results.Ok(new { success = true });
    }
    return comOk ? Results.Ok(new { success = true }) : Results.NotFound();
}
app.MapDelete("/api/tasks/{id}", DeleteTaskAsync);
app.MapDelete("/hs/taskchecklist-api/tasks/{id}", DeleteTaskAsync);

// Проверка работоспособности службы (health-check)
app.MapGet("/health", () => Results.Ok(new
{
    status = "Healthy",
    product = AppBranding.ProductName,
    demoLabel = AppBranding.DemoLabel,
    version = AppBranding.ProductVersion,
    developers = AppBranding.DevelopersLine,
    copyright = AppBranding.Copyright,
    port = listenPort,
    listenHost,
    oneSConnected = comBridge.IsConnected,
    timestamp = DateTime.UtcNow
}));

// Сведения о продукте и текущей конфигурации (без секретов)
app.MapGet("/api/info", () => Results.Ok(new
{
    product = AppBranding.ProductName,
    demoLabel = AppBranding.DemoLabel,
    version = AppBranding.ProductVersion,
    developers = AppBranding.DevelopersLine,
    copyright = AppBranding.Copyright,
    serviceName = AppBranding.WebServiceName,
    port = listenPort,
    listenHost,
    allowNetworkAccess = serverConfig.AllowNetworkAccess,
    oneSEnabled = serverConfig.OneSEnabled,
    oneSPlatformPath = serverConfig.OneSPlatformPath,
    oneSInfobasePath = comBridge.ConnectedInfobasePath ?? serverConfig.OneSInfobasePath,
    useDemoInfobase = serverConfig.UseDemoInfobase,
    oneSConnected = comBridge.IsConnected,
    dataDir
}));

// Получить параметры подключения к 1С (без передачи открытого пароля)
app.MapGet("/api/ones-config", () => Results.Ok(new
{
    oneSEnabled = serverConfig.OneSEnabled,
    oneSPlatformPath = serverConfig.OneSPlatformPath,
    oneSInfobasePath = serverConfig.OneSInfobasePath,
    useDemoInfobase = serverConfig.UseDemoInfobase,
    oneSUsername = serverConfig.OneSUsername,
    hasPassword = !string.IsNullOrEmpty(serverConfig.OneSEncryptedPassword),
    oneSApacheUrl = serverConfig.OneSApacheUrl,
    oneSConnected = comBridge.IsConnected,
    connectedInfobase = comBridge.ConnectedInfobasePath,
    comError = comBridge.LastError,
    suggestedPlatformPath = OneSEnvironmentValidator.SuggestPlatformDirectoryFromRegistry() ?? string.Empty
}));

// Сохранить параметры подключения к 1С (все поля 1С необязательны; можно работать без 1С)
app.MapPost("/api/ones-config", async (UpdateOneSConfigRequest req) =>
{
    string platformPath = (req.OneSPlatformPath ?? string.Empty).Trim();
    string infobasePath = (req.OneSInfobasePath ?? string.Empty).Trim();
    string apacheUrl = (req.OneSApacheUrl ?? string.Empty).Trim();

    if (req.OneSEnabled)
    {
        if (!string.IsNullOrEmpty(platformPath))
        {
            var platCheck = OneSEnvironmentValidator.ValidatePlatformDirectory(platformPath);
            if (!platCheck.IsValid)
            {
                return Results.BadRequest(new { saved = false, error = platCheck.Message });
            }
            platformPath = platCheck.PlatformBinDirectory;
        }

        if (!req.UseDemoInfobase && !string.IsNullOrEmpty(infobasePath))
        {
            var ibCheck = OneSEnvironmentValidator.ValidateInfobaseDirectory(infobasePath);
            if (!ibCheck.IsValid)
            {
                return Results.BadRequest(new { saved = false, error = ibCheck.Message });
            }
        }
    }

    serverConfig.OneSEnabled = req.OneSEnabled;
    serverConfig.OneSPlatformPath = platformPath;
    serverConfig.OneSInfobasePath = infobasePath;
    serverConfig.UseDemoInfobase = req.UseDemoInfobase;
    serverConfig.OneSUsername = (req.OneSUsername ?? string.Empty).Trim();
    serverConfig.OneSApacheUrl = apacheUrl;

    if (req.ClearPassword)
    {
        serverConfig.OneSEncryptedPassword = string.Empty;
    }
    else if (!string.IsNullOrEmpty(req.OneSPassword))
    {
        serverConfig.SetOneSPasswordPlain(req.OneSPassword);
    }

    ApplyOneSConnectionCredentials();
    comBridge.Disconnect();

    bool persistedToDisk = false;
    string diskNote = string.Empty;
    try
    {
        BridgeConfigStore.SaveServerConfig(serverConfig);
        persistedToDisk = true;
    }
    catch (UnauthorizedAccessException)
    {
        diskNote = " (применено в памяти текущего сеанса; для записи в ProgramData требуются права администратора)";
    }
    catch (Exception ex)
    {
        diskNote = $" (ошибка записи на диск: {ex.Message})";
    }

    bool apacheOk = false;
    bool comOk = false;
    if (serverConfig.OneSEnabled)
    {
        if (!string.IsNullOrWhiteSpace(apacheBaseUrl))
        {
            var probe = await SendToApacheAsync(HttpMethod.Get, "checklists", bypassCooldown: true);
            apacheOk = probe.Reachable && probe.Success;
        }
        if (!apacheOk && OperatingSystem.IsWindows())
        {
            comOk = comBridge.TryConnect(
                serverConfig.OneSInfobasePath,
                oneSUser,
                oneSPass,
                baseDir,
                serverConfig.OneSPlatformPath,
                serverConfig.UseDemoInfobase,
                force: true);
        }
    }

    string statusMsg = !serverConfig.OneSEnabled
        ? $"Режим работы без 1С сохранён{diskNote}."
        : (apacheOk || comOk
            ? $"Подключение к 1С успешно установлено{diskNote}."
            : $"Настройки 1С сохранены{diskNote}. {comBridge.LastError ?? "Активен автономный демо-режим."}");

    logger.Info($"Обновлена конфигурация 1С через API: OneSEnabled={serverConfig.OneSEnabled}, ComConnected={comOk}, ApacheConnected={apacheOk}");
    return Results.Ok(new
    {
        saved = true,
        persistedToDisk,
        oneSEnabled = serverConfig.OneSEnabled,
        oneSConnected = apacheOk || comOk,
        comConnected = comOk,
        apacheConnected = apacheOk,
        connectedInfobase = comBridge.ConnectedInfobasePath,
        comError = comBridge.LastError,
        message = statusMsg
    });
});

// Статус сервера
app.MapGet("/api/status", async () =>
{
    var probe = await SendToApacheAsync(HttpMethod.Get, "checklists", bypassCooldown: false);
    var apacheOk = probe.Reachable && probe.Success;
    if (serverConfig.OneSEnabled && !apacheOk && OperatingSystem.IsWindows() && !comBridge.IsConnected)
    {
        comBridge.TryConnect(
            serverConfig.OneSInfobasePath,
            oneSUser,
            oneSPass,
            baseDir,
            serverConfig.OneSPlatformPath,
            serverConfig.UseDemoInfobase);
    }
    var tpls = LoadTemplates();
    var tsks = LoadTasks();
    return Results.Ok(new
    {
        status = "Online",
        product = AppBranding.ProductName,
        demoLabel = AppBranding.DemoLabel,
        version = AppBranding.ProductVersion,
        developers = AppBranding.DevelopersLine,
        copyright = AppBranding.Copyright,
        oneSEnabled = serverConfig.OneSEnabled,
        oneSConnected = serverConfig.OneSEnabled && (apacheOk || comBridge.IsConnected),
        apacheConnected = apacheOk,
        comConnected = serverConfig.OneSEnabled && comBridge.IsConnected,
        comInfobase = comBridge.ConnectedInfobasePath,
        comError = comBridge.LastError,
        apacheUrl = apacheBaseUrl,
        templatesCount = tpls.Count,
        tasksCount = tsks.Count,
        port = listenPort,
        listenHost
    });
});

logger.Info($"Веб-шлюз запущен: {listenUrl} (каталог данных: {dataDir})");
Console.WriteLine("=================================================================");
Console.WriteLine($" {AppBranding.ProductName} v{AppBranding.ProductVersion}");
Console.WriteLine($" Адрес: {listenUrl} | Служба: {AppBranding.WebServiceName}");
Console.WriteLine("=================================================================");

if (openBrowserAfterStart && !noBrowserArg && OperatingSystem.IsWindows() && Environment.UserInteractive && !isWindowsService)
{
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        try
        {
            Process.Start(new ProcessStartInfo($"http://127.0.0.1:{listenPort}/") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            logger.Warn($"Не удалось автоматически открыть браузер: {ex.Message}");
        }
    });
}

app.Run();

public sealed record UpdateOneSConfigRequest(
    bool OneSEnabled,
    string? OneSPlatformPath,
    string? OneSInfobasePath,
    bool UseDemoInfobase,
    string? OneSUsername,
    string? OneSPassword,
    bool ClearPassword,
    string? OneSApacheUrl);

internal static class ConsoleWindowHelper
{
    private const int SwHide = 0;
    private const int SwShow = 5;

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    public static void Hide()
    {
        IntPtr hwnd = GetConsoleWindow();
        if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SwHide);
    }

    public static void Show()
    {
        IntPtr hwnd = GetConsoleWindow();
        if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SwShow);
    }

    public static bool ShowStartupDialog(ServerBridgeConfig config, out bool openBrowser)
    {
        bool result = false;
        bool openBrowserSelected = true;
        Exception? dialogEx = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new System.Windows.Application
                {
                    ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown
                };
                var wnd = new ChecklistBridge.Web.StartupConfigWindow(config);
                result = wnd.ShowDialog() == true;
                openBrowserSelected = wnd.OpenBrowserOnStart;
                app.Shutdown();
            }
            catch (Exception ex)
            {
                dialogEx = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        openBrowser = openBrowserSelected;
        if (dialogEx != null)
        {
            Show();
            Console.WriteLine($"[ПРЕДУПРЕЖДЕНИЕ] Не удалось открыть мини-окно настройки: {dialogEx.Message}");
            return true;
        }
        return result;
    }
}
