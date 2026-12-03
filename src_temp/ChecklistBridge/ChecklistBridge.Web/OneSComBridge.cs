using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ChecklistBridge.Core.Configuration;
using ChecklistBridge.Core.Models;

namespace ChecklistBridge.Web;

public sealed class OneSComBridge
{
    private readonly object _lock = new();
    private dynamic? _conn;
    private DateTime _lastAttemptUtc = DateTime.MinValue;
    public bool IsConnected { get; private set; }
    public string? LastError { get; private set; }
    public string? ConnectedInfobasePath { get; private set; }

    public void Disconnect()
    {
        lock (_lock)
        {
            _conn = null;
            IsConnected = false;
            ConnectedInfobasePath = null;
            LastError = null;
            _lastAttemptUtc = DateTime.MinValue;
        }
    }

    public bool TryConnect(
        string? infobasePath,
        string? username,
        string? password,
        string baseDir,
        string? platformPath = null,
        bool useDemoInfobase = true,
        bool force = false)
    {
        if (!OperatingSystem.IsWindows())
        {
            LastError = "COM-подключение 1С поддерживается только в Windows";
            return false;
        }
        if (IsConnected && _conn != null) return true;
        if (!force && (DateTime.UtcNow - _lastAttemptUtc).TotalSeconds < 60) return false;
        if (!System.Threading.Monitor.TryEnter(_lock)) return false;
        try
        {
            if (IsConnected && _conn != null) return true;
            _lastAttemptUtc = DateTime.UtcNow;

            try
            {
                string? fullIbPath = ResolveInfobasePath(infobasePath, baseDir, useDemoInfobase);
                if (fullIbPath == null)
                {
                    LastError = "Информационная база 1С не задана или файл 1Cv8.1CD не найден";
                    return false;
                }

                if (!string.IsNullOrWhiteSpace(platformPath))
                {
                    var platCheck = OneSEnvironmentValidator.ValidatePlatformDirectory(platformPath);
                    if (!platCheck.IsValid)
                    {
                        LastError = platCheck.Message;
                        return false;
                    }
                    if (!platCheck.HasComConnector || !platCheck.Is64Bit)
                    {
                        LastError = "Выбрана 32-разрядная платформа или отсутствует comcntr.dll; COM-синхронизация отключена";
                        return false;
                    }
                    EnsureComRegisteredForCurrentUser(platCheck.ComConnectorPath);
                }

                var comType = Type.GetTypeFromProgID("V83.COMConnector");
                if (comType == null)
                {
                    LastError = "COM-компонент V83.COMConnector не зарегистрирован";
                    return false;
                }

                var connector = Activator.CreateInstance(comType);
                if (connector == null)
                {
                    LastError = "Не удалось создать экземпляр V83.COMConnector";
                    return false;
                }

                string connStr = string.IsNullOrWhiteSpace(username)
                    ? $"File=\"{fullIbPath}\";"
                    : $"File=\"{fullIbPath}\";Usr=\"{username}\";Pwd=\"{password ?? string.Empty}\";";

                _conn = comType.InvokeMember("Connect", BindingFlags.InvokeMethod, null, connector, new object[] { connStr });
                if (_conn != null)
                {
                    IsConnected = true;
                    ConnectedInfobasePath = fullIbPath;
                    LastError = null;
                    Console.WriteLine($"[1C COM] Успешное подключение к 1С: {fullIbPath}");
                    return true;
                }
            }
            catch (Exception ex)
            {
                string raw = (ex.InnerException?.Message ?? ex.Message ?? "Ошибка подключения к 1С")
                    .Replace("\r", " ")
                    .Replace("\n", " — ")
                    .Trim();
                if (raw.Contains("Неверно указан пользователь или пароль", StringComparison.OrdinalIgnoreCase))
                {
                    LastError = "Неверный логин или пароль базы 1С (укажите их при запуске / в «Настройка 1С» или выберите режим без 1С)";
                }
                else
                {
                    LastError = raw;
                }
                IsConnected = false;
                _conn = null;
                Console.WriteLine($"[1C COM] Подключение недоступно: {LastError}");
            }
            return false;
        }
        finally
        {
            System.Threading.Monitor.Exit(_lock);
        }
    }

    private static string? ResolveInfobasePath(string? configuredPath, string baseDir, bool useDemoInfobase)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            string expanded = Environment.ExpandEnvironmentVariables(configuredPath.Trim());
            var check = OneSEnvironmentValidator.ValidateInfobaseDirectory(expanded);
            if (check.IsValid)
            {
                return Path.GetDirectoryName(check.DatabaseFilePath);
            }
        }

        if (!useDemoInfobase) return null;

        string[] demoCandidates =
        {
            Path.GetFullPath(Path.Combine(baseDir, "1C_Base")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "1C_Base")),
            Path.GetFullPath(Path.Combine(baseDir, "DemoBase")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "DemoBase"))
        };
        return demoCandidates.FirstOrDefault(p => File.Exists(Path.Combine(p, "1Cv8.1CD")));
    }

    private static void EnsureComRegisteredForCurrentUser(string comDllPath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(comDllPath) || !File.Exists(comDllPath))
            return;

        try
        {
            if (Type.GetTypeFromProgID("V83.COMConnector") != null) return;

            using var progKey = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\V83.COMConnector");
            progKey?.SetValue(null, "V83.COMConnector");
            using var progClsid = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\V83.COMConnector\CLSID");
            progClsid?.SetValue(null, "{181E893D-73A4-4722-B61D-D604B3D67D47}");

            using var clsid = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\CLSID\{181E893D-73A4-4722-B61D-D604B3D67D47}");
            clsid?.SetValue(null, "V83.COMConnector");
            using var inproc = clsid?.CreateSubKey("InprocServer32");
            inproc?.SetValue(null, comDllPath);
            inproc?.SetValue("ThreadingModel", "Apartment");
        }
        catch
        {
        }
    }

    private static string Trunc(string? s, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var t = s.Trim();
        return t.Length <= maxLen ? t : t.Substring(0, maxLen);
    }

    private string RefToUuid(dynamic refObj)
    {
        var conn = _conn;
        if (conn == null) return "";
        return Convert.ToString(conn.String(refObj.УникальныйИдентификатор())) ?? "";
    }

    private dynamic? FindTemplateRef(string idOrCode)
    {
        var conn = _conn;
        if (conn == null || string.IsNullOrWhiteSpace(idOrCode)) return null;
        try
        {
            var uid = conn.NewObject("УникальныйИдентификатор", idOrCode);
            var tplRef = conn.Справочники.ЧЛЗ_ШаблонЧеклиста.ПолучитьСсылку(uid);
            var q = conn.NewObject("Запрос");
            q.Текст = "ВЫБРАТЬ Ссылка ИЗ Справочник.ЧЛЗ_ШаблонЧеклиста ГДЕ Ссылка = &Ссылка";
            q.УстановитьПараметр("Ссылка", tplRef);
            if (!q.Выполнить().Пустой()) return tplRef;
        }
        catch { }

        try
        {
            var found = conn.Справочники.ЧЛЗ_ШаблонЧеклиста.НайтиПоКоду(idOrCode);
            if (conn.ЗначениеЗаполнено(found)) return found;
        }
        catch { }

        return null;
    }

    private dynamic? FindTaskRef(string idOrNumber)
    {
        var conn = _conn;
        if (conn == null || string.IsNullOrWhiteSpace(idOrNumber)) return null;
        try
        {
            var uid = conn.NewObject("УникальныйИдентификатор", idOrNumber);
            var taskRef = conn.Задачи.ЧЛЗ_ЗадачиДляВыполнения.ПолучитьСсылку(uid);
            var q = conn.NewObject("Запрос");
            q.Текст = "ВЫБРАТЬ Ссылка ИЗ Задача.ЧЛЗ_ЗадачиДляВыполнения ГДЕ Ссылка = &Ссылка";
            q.УстановитьПараметр("Ссылка", taskRef);
            if (!q.Выполнить().Пустой()) return taskRef;
        }
        catch { }

        try
        {
            var found = conn.Задачи.ЧЛЗ_ЗадачиДляВыполнения.НайтиПоНомеру(idOrNumber);
            if (conn.ЗначениеЗаполнено(found)) return found;
        }
        catch { }

        return null;
    }

    private List<ChecklistItem> ReadTemplateRows(dynamic tplRef)
    {
        var list = new List<ChecklistItem>();
        var q = _conn!.NewObject("Запрос");
        q.Текст =
            "ВЫБРАТЬ\n" +
            "    Т.НомерСтроки КАК НомерСтроки,\n" +
            "    Т.ОписаниеЗадачи КАК ОписаниеЗадачи,\n" +
            "    Т.ВидФигуры КАК ВидФигуры,\n" +
            "    Т.КоординатаX КАК КоординатаX,\n" +
            "    Т.КоординатаY КАК КоординатаY,\n" +
            "    Т.СледующийШаг КАК СледующийШаг,\n" +
            "    Т.СледующийШаг2 КАК СледующийШаг2,\n" +
            "    Т.СледующийШаг3 КАК СледующийШаг3,\n" +
            "    Т.СледующийШаг4 КАК СледующийШаг4\n" +
            "ИЗ\n" +
            "    Справочник.ЧЛЗ_ШаблонЧеклиста.ШаблонТЧХ КАК Т\n" +
            "ГДЕ\n" +
            "    Т.Ссылка = &Ссылка\n" +
            "УПОРЯДОЧИТЬ ПО\n" +
            "    Т.НомерСтроки";
        q.УстановитьПараметр("Ссылка", tplRef);
        var sel = q.Выполнить().Выбрать();
        while (sel.Следующий())
        {
            list.Add(new ChecklistItem
            {
                LineNumber = Convert.ToInt32(sel.НомерСтроки),
                TaskDescription = Convert.ToString(sel.ОписаниеЗадачи) ?? "",
                ShapeType = string.IsNullOrWhiteSpace(Convert.ToString(sel.ВидФигуры)) ? "Activity" : Convert.ToString(sel.ВидФигуры),
                X = Convert.ToDecimal(sel.КоординатаX),
                Y = Convert.ToDecimal(sel.КоординатаY),
                NextStep = Convert.ToInt32(sel.СледующийШаг),
                NextStep2 = Convert.ToString(sel.СледующийШаг2) ?? "",
                NextStep3 = Convert.ToString(sel.СледующийШаг3) ?? "",
                NextStep4 = Convert.ToString(sel.СледующийШаг4) ?? ""
            });
        }
        return list;
    }

    private static void WriteTemplateRows(dynamic tplObj, IEnumerable<ChecklistItemDto>? items)
    {
        tplObj.ШаблонТЧХ.Очистить();
        if (items == null) return;
        foreach (var dto in items)
        {
            var row = tplObj.ШаблонТЧХ.Добавить();
            row.ОписаниеЗадачи = Trunc(dto.TaskDescription, 25);
            row.ВидФигуры = Trunc(string.IsNullOrWhiteSpace(dto.ShapeType) ? "Activity" : dto.ShapeType, 10);
            row.КоординатаX = (double)dto.X;
            row.КоординатаY = (double)dto.Y;
            row.СледующийШаг = dto.NextStep;
            row.СледующийШаг2 = dto.NextStep2 ?? "";
            row.СледующийШаг3 = dto.NextStep3 ?? "";
            row.СледующийШаг4 = dto.NextStep4 ?? "";
        }
    }

    public List<ChecklistTemplate>? GetTemplates()
    {
        lock (_lock)
        {
            var conn = _conn;
            if (!IsConnected || conn == null) return null;
            try
            {
                var q = conn.NewObject("Запрос");
                q.Текст =
                    "ВЫБРАТЬ\n" +
                    "    Ч.Ссылка КАК Ссылка,\n" +
                    "    Ч.Код КАК Код,\n" +
                    "    Ч.Наименование КАК Наименование\n" +
                    "ИЗ\n" +
                    "    Справочник.ЧЛЗ_ШаблонЧеклиста КАК Ч\n" +
                    "ГДЕ\n" +
                    "    Ч.ПометкаУдаления = ЛОЖЬ\n" +
                    "УПОРЯДОЧИТЬ ПО\n" +
                    "    Ч.Наименование";
                var sel = q.Выполнить().Выбрать();
                var result = new List<ChecklistTemplate>();
                while (sel.Следующий())
                {
                    var r = sel.Ссылка;
                    result.Add(new ChecklistTemplate
                    {
                        Id = RefToUuid(r),
                        Code = Convert.ToString(sel.Код) ?? "",
                        Description = Convert.ToString(sel.Наименование) ?? "",
                        Items = ReadTemplateRows(r)
                    });
                }
                return result;
            }
            catch (Exception ex)
            {
                LastError = ex.InnerException?.Message ?? ex.Message;
                return null;
            }
        }
    }

    public ChecklistTemplate? GetTemplateById(string id)
    {
        lock (_lock)
        {
            if (!IsConnected || _conn == null) return null;
            try
            {
                var r = FindTemplateRef(id);
                if (r == null) return null;
                var obj = r.ПолучитьОбъект();
                return new ChecklistTemplate
                {
                    Id = RefToUuid(r),
                    Code = Convert.ToString(obj.Код) ?? "",
                    Description = Convert.ToString(obj.Наименование) ?? "",
                    Items = ReadTemplateRows(r)
                };
            }
            catch
            {
                return null;
            }
        }
    }

    public ChecklistTemplate? CreateTemplate(CreateChecklistRequest req)
    {
        lock (_lock)
        {
            var conn = _conn;
            if (!IsConnected || conn == null) return null;
            try
            {
                var obj = conn.Справочники.ЧЛЗ_ШаблонЧеклиста.СоздатьЭлемент();
                obj.Наименование = Trunc(req.Description, 100);
                WriteTemplateRows(obj, req.Items);
                obj.Записать();
                return new ChecklistTemplate
                {
                    Id = RefToUuid(obj.Ссылка),
                    Code = Convert.ToString(obj.Код) ?? "",
                    Description = Convert.ToString(obj.Наименование) ?? "",
                    Items = ReadTemplateRows(obj.Ссылка)
                };
            }
            catch (Exception ex)
            {
                LastError = ex.InnerException?.Message ?? ex.Message;
                return null;
            }
        }
    }

    public ChecklistTemplate? UpdateTemplate(string id, UpdateChecklistRequest req)
    {
        lock (_lock)
        {
            if (!IsConnected || _conn == null) return null;
            try
            {
                var r = FindTemplateRef(id);
                if (r == null) return null;
                var obj = r.ПолучитьОбъект();
                if (!string.IsNullOrWhiteSpace(req.Description))
                {
                    obj.Наименование = Trunc(req.Description, 100);
                }
                if (req.Items != null)
                {
                    WriteTemplateRows(obj, req.Items);
                }
                obj.Записать();
                return new ChecklistTemplate
                {
                    Id = RefToUuid(obj.Ссылка),
                    Code = Convert.ToString(obj.Код) ?? "",
                    Description = Convert.ToString(obj.Наименование) ?? "",
                    Items = ReadTemplateRows(obj.Ссылка)
                };
            }
            catch (Exception ex)
            {
                LastError = ex.InnerException?.Message ?? ex.Message;
                return null;
            }
        }
    }

    public bool DeleteTemplate(string id)
    {
        lock (_lock)
        {
            if (!IsConnected || _conn == null) return false;
            try
            {
                var r = FindTemplateRef(id);
                if (r == null) return false;
                var obj = r.ПолучитьОбъект();
                obj.УстановитьПометкуУдаления(true);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    private ChecklistTask ReadTaskFromRef(dynamic taskRef, string? num = null, string? desc = null, bool? completed = null, bool? condRes = null, dynamic? tplRef = null)
    {
        if (num == null)
        {
            var obj = taskRef.ПолучитьОбъект();
            num = Convert.ToString(obj.Номер) ?? "";
            desc = Convert.ToString(obj.Наименование) ?? "";
            completed = Convert.ToBoolean(obj.Выполнена);
            condRes = Convert.ToBoolean(obj.РезультатУсловия);
            tplRef = obj.ШаблонЧеклиста;
        }

        var conn = _conn!;
        TemplateReference? tplInfo = null;
        if (tplRef != null && conn.ЗначениеЗаполнено(tplRef))
        {
            tplInfo = new TemplateReference
            {
                Id = RefToUuid(tplRef),
                Description = Convert.ToString(conn.String(tplRef)) ?? ""
            };
        }

        var items = new List<ChecklistTaskItem>();
        var q = _conn!.NewObject("Запрос");
        q.Текст =
            "ВЫБРАТЬ\n" +
            "    Т.НомерСтроки КАК НомерСтроки,\n" +
            "    Т.ОписаниеЗадачи КАК ОписаниеЗадачи,\n" +
            "    Т.Выполнено КАК Выполнено\n" +
            "ИЗ\n" +
            "    Задача.ЧЛЗ_ЗадачиДляВыполнения.ЧеклистТЧ КАК Т\n" +
            "ГДЕ\n" +
            "    Т.Ссылка = &Ссылка\n" +
            "УПОРЯДОЧИТЬ ПО\n" +
            "    Т.НомерСтроки";
        q.УстановитьПараметр("Ссылка", taskRef);
        var sel = q.Выполнить().Выбрать();
        while (sel.Следующий())
        {
            items.Add(new ChecklistTaskItem
            {
                LineNumber = Convert.ToInt32(sel.НомерСтроки),
                TaskDescription = Convert.ToString(sel.ОписаниеЗадачи) ?? "",
                ShapeType = "Activity",
                Completed = Convert.ToBoolean(sel.Выполнено),
                Comment = ""
            });
        }

        return new ChecklistTask
        {
            Id = RefToUuid(taskRef),
            Number = num ?? "",
            Description = desc ?? "",
            Completed = completed ?? false,
            ConditionResult = condRes ?? false,
            ChecklistTemplate = tplInfo,
            Checklist = items
        };
    }

    public List<ChecklistTask>? GetTasks()
    {
        lock (_lock)
        {
            var conn = _conn;
            if (!IsConnected || conn == null) return null;
            try
            {
                var q = conn.NewObject("Запрос");
                q.Текст =
                    "ВЫБРАТЬ\n" +
                    "    З.Ссылка КАК Ссылка,\n" +
                    "    З.Номер КАК Номер,\n" +
                    "    З.Наименование КАК Наименование,\n" +
                    "    З.Выполнена КАК Выполнена,\n" +
                    "    З.РезультатУсловия КАК РезультатУсловия,\n" +
                    "    З.ШаблонЧеклиста КАК ШаблонЧеклиста\n" +
                    "ИЗ\n" +
                    "    Задача.ЧЛЗ_ЗадачиДляВыполнения КАК З\n" +
                    "ГДЕ\n" +
                    "    З.ПометкаУдаления = ЛОЖЬ\n" +
                    "УПОРЯДОЧИТЬ ПО\n" +
                    "    З.Дата УБЫВ";
                var sel = q.Выполнить().Выбрать();
                var list = new List<ChecklistTask>();
                while (sel.Следующий())
                {
                    list.Add(ReadTaskFromRef(
                        sel.Ссылка,
                        Convert.ToString(sel.Номер) ?? "",
                        Convert.ToString(sel.Наименование) ?? "",
                        Convert.ToBoolean(sel.Выполнена),
                        Convert.ToBoolean(sel.РезультатУсловия),
                        sel.ШаблонЧеклиста));
                }
                return list;
            }
            catch (Exception ex)
            {
                LastError = ex.InnerException?.Message ?? ex.Message;
                return null;
            }
        }
    }

    public ChecklistTask? GetTaskById(string id)
    {
        lock (_lock)
        {
            if (!IsConnected || _conn == null) return null;
            try
            {
                var r = FindTaskRef(id);
                return r == null ? null : ReadTaskFromRef(r);
            }
            catch
            {
                return null;
            }
        }
    }

    public ChecklistTask? CreateTask(CreateTaskRequest req)
    {
        lock (_lock)
        {
            var conn = _conn;
            if (!IsConnected || conn == null) return null;
            try
            {
                var taskObj = conn.Задачи.ЧЛЗ_ЗадачиДляВыполнения.СоздатьЗадачу();
                taskObj.Наименование = string.IsNullOrWhiteSpace(req.Description)
                    ? "Выполнение чеклиста"
                    : Trunc(req.Description, 100);
                taskObj.ЧеклистТЧ.Очистить();

                if (req.CustomItems != null && req.CustomItems.Count > 0)
                {
                    foreach (var step in req.CustomItems)
                    {
                        if (string.IsNullOrWhiteSpace(step)) continue;
                        var row = taskObj.ЧеклистТЧ.Добавить();
                        row.ОписаниеЗадачи = Trunc(step, 200);
                        row.Выполнено = false;
                    }
                }
                else if (!string.IsNullOrWhiteSpace(req.TemplateId))
                {
                    var tplRef = FindTemplateRef(req.TemplateId);
                    if (tplRef != null)
                    {
                        taskObj.ШаблонЧеклиста = tplRef;
                        var tplObj = tplRef.ПолучитьОбъект();
                        foreach (var srcRow in tplObj.ШаблонТЧХ)
                        {
                            var dstRow = taskObj.ЧеклистТЧ.Добавить();
                            dstRow.ОписаниеЗадачи = srcRow.ОписаниеЗадачи;
                            dstRow.Выполнено = false;
                        }
                    }
                }

                taskObj.Записать();
                var created = ReadTaskFromRef(taskObj.Ссылка);
                if (!string.IsNullOrWhiteSpace(req.ResultNote)) created.ResultNote = req.ResultNote;
                return created;
            }
            catch (Exception ex)
            {
                LastError = ex.InnerException?.Message ?? ex.Message;
                return null;
            }
        }
    }

    public ChecklistTask? UpdateTask(string id, UpdateTaskRequest req)
    {
        lock (_lock)
        {
            if (!IsConnected || _conn == null) return null;
            try
            {
                var r = FindTaskRef(id);
                if (r == null) return null;
                var obj = r.ПолучитьОбъект();

                if (req.ConditionResult.HasValue)
                {
                    obj.РезультатУсловия = req.ConditionResult.Value;
                }
                if (req.Completed.HasValue)
                {
                    obj.Выполнена = req.Completed.Value;
                }
                if (!string.IsNullOrWhiteSpace(req.AddStepDescription))
                {
                    var newRow = obj.ЧеклистТЧ.Добавить();
                    newRow.ОписаниеЗадачи = Trunc(req.AddStepDescription, 200);
                    newRow.Выполнено = false;
                }
                if (req.Checklist != null)
                {
                    int total = Convert.ToInt32(obj.ЧеклистТЧ.Количество());
                    foreach (var upd in req.Checklist)
                    {
                        if (upd.LineNumber >= 1 && upd.LineNumber <= total)
                        {
                            var row = obj.ЧеклистТЧ.Получить(upd.LineNumber - 1);
                            if (upd.Completed.HasValue) row.Выполнено = upd.Completed.Value;
                            if (!string.IsNullOrWhiteSpace(upd.TaskDescription)) row.ОписаниеЗадачи = Trunc(upd.TaskDescription, 200);
                        }
                    }
                }

                obj.Записать();
                return ReadTaskFromRef(obj.Ссылка);
            }
            catch (Exception ex)
            {
                LastError = ex.InnerException?.Message ?? ex.Message;
                return null;
            }
        }
    }

    public bool DeleteTask(string id)
    {
        lock (_lock)
        {
            if (!IsConnected || _conn == null) return false;
            try
            {
                var r = FindTaskRef(id);
                if (r == null) return false;
                var obj = r.ПолучитьОбъект();
                obj.УстановитьПометкуУдаления(true);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
