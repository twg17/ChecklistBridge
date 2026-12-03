using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using ChecklistBridge.Core.Configuration;
using ChecklistBridge.Core.Models;
using ChecklistBridge.Core.Services;
using ChecklistBridge.Wpf.Views;

namespace ChecklistBridge.Wpf.ViewModels;

public class MainViewModel : BaseViewModel
{
    private IOneSApiClient? _apiClient;

    private string _baseUrl = "http://127.0.0.1:5000";
    public string BaseUrl
    {
        get => _baseUrl;
        set => SetProperty(ref _baseUrl, value);
    }

    private string _username = "";
    public string Username
    {
        get => _username;
        set => SetProperty(ref _username, value);
    }

    private string _password = "";
    public string Password
    {
        get => _password;
        set => SetProperty(ref _password, value);
    }

    public ClientUserSettings CurrentSettings { get; private set; } = new();

    private bool _isConnected;
    public bool IsConnected
    {
        get => _isConnected;
        set => SetProperty(ref _isConnected, value);
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                UpdateCommandStates();
            }
        }
    }

    private string _statusMessage = "Готов к подключению к 1С";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public ObservableCollection<ChecklistTemplateViewModel> Templates { get; } = new();

    private ChecklistTemplateViewModel? _selectedTemplate;
    public ChecklistTemplateViewModel? SelectedTemplate
    {
        get => _selectedTemplate;
        set
        {
            if (SetProperty(ref _selectedTemplate, value))
            {
                UpdateCommandStates();
            }
        }
    }

    public ObservableCollection<TaskViewModel> Tasks { get; } = new();

    private TaskViewModel? _selectedTask;
    public TaskViewModel? SelectedTask
    {
        get => _selectedTask;
        set => SetProperty(ref _selectedTask, value);
    }

    public ICommand ConnectCommand { get; }
    public ICommand RefreshTemplatesCommand { get; }
    public ICommand RefreshTasksCommand { get; }
    public ICommand RefreshAllCommand { get; }
    public ICommand CreateTemplateCommand { get; }
    public ICommand DeleteTemplateCommand { get; }
    public ICommand CreateTaskCommand { get; }
    public ICommand CreateTaskForSelectedTemplateCommand { get; }

    public MainViewModel()
    {
        LoadSavedSettings();

        ConnectCommand = new RelayCommand(async () => await ConnectAsync(), () => !IsBusy);
        RefreshTemplatesCommand = new RelayCommand(async () => await SmartRefreshTemplatesAsync(), () => !IsBusy);
        RefreshTasksCommand = new RelayCommand(async () => await SmartRefreshTasksAsync(), () => !IsBusy);
        RefreshAllCommand = new RelayCommand(async () => await SmartRefreshAllAsync(), () => !IsBusy);

        CreateTemplateCommand = new RelayCommand(async () => await CreateTemplateAsync(), () => !IsBusy);
        DeleteTemplateCommand = new RelayCommand(async () => await DeleteTemplateAsync(), () => !IsBusy && SelectedTemplate != null);

        CreateTaskCommand = new RelayCommand(async () => await CreateTaskAsync(null), () => !IsBusy);
        CreateTaskForSelectedTemplateCommand = new RelayCommand(async () => await CreateTaskAsync(SelectedTemplate?.Id), () => !IsBusy && SelectedTemplate != null);

        // Инициализация демонстрационных шаблонов для автономного режима (БЕЗ 1С)
        LoadSampleTemplatesIfEmpty();

        // Автоматическое подключение к локальному мосту/серверу 1С при запуске
        _ = Task.Run(async () =>
        {
            await Task.Delay(400);
            if (Application.Current != null)
            {
                await Application.Current.Dispatcher.InvokeAsync(async () =>
                {
                    await SmartRefreshTemplatesAsync();
                });
            }
        });
    }

    public void LoadSavedSettings()
    {
        AppPaths.EnsureUserLocalStructure();
        var userCfg = BridgeConfigStore.LoadClientSettings();
        if (string.IsNullOrWhiteSpace(userCfg.ServerUrl))
        {
            var srvCfg = BridgeConfigStore.LoadServerConfig();
            int port = srvCfg.Port > 0 ? srvCfg.Port : 5000;
            userCfg.ServerUrl = $"http://127.0.0.1:{port}";
        }
        if (string.IsNullOrWhiteSpace(userCfg.Username))
        {
            var srvCfg = BridgeConfigStore.LoadServerConfig();
            if (!string.IsNullOrWhiteSpace(srvCfg.OneSUsername))
            {
                userCfg.Username = srvCfg.OneSUsername;
            }
        }
        CurrentSettings = userCfg;
        BaseUrl = userCfg.ServerUrl;
        Username = userCfg.Username;
        Password = userCfg.GetPasswordPlain();
    }

    public void ApplySettings(ClientUserSettings settings)
    {
        CurrentSettings = settings;
        BaseUrl = settings.ServerUrl;
        Username = settings.Username;
        Password = settings.GetPasswordPlain();
        _ = ConnectAsync();
    }

    private void LoadSampleTemplatesIfEmpty()
    {
        if (Templates.Any()) return;

        var sample1 = new ChecklistTemplate
        {
            Id = "sample-1",
            Code = "00001",
            Description = "Регламент ввода нового сотрудника",
            Items = new List<ChecklistItem>
            {
                new ChecklistItem { LineNumber = 1, TaskDescription = "Старт процесса адаптации", ShapeType = "Start", X = 220, Y = 40, NextStep = 2 },
                new ChecklistItem { LineNumber = 2, TaskDescription = "Проверка наличия рабочего места и ПК", ShapeType = "Condition", X = 220, Y = 150, NextStep = 3, NextStep2 = "1" },
                new ChecklistItem { LineNumber = 3, TaskDescription = "Оформление документов в отделе кадров", ShapeType = "Activity", X = 220, Y = 260, NextStep = 4 },
                new ChecklistItem { LineNumber = 4, TaskDescription = "Выдача доступов к корпоративной почте и 1С", ShapeType = "Activity", X = 220, Y = 370, NextStep = 5 },
                new ChecklistItem { LineNumber = 5, TaskDescription = "Завершение адаптации", ShapeType = "Finish", X = 220, Y = 480, NextStep = 0 }
            }
        };

        var sample2 = new ChecklistTemplate
        {
            Id = "sample-2",
            Code = "00002",
            Description = "Контроль качества сборки заказа",
            Items = new List<ChecklistItem>
            {
                new ChecklistItem { LineNumber = 1, TaskDescription = "Старт проверки заказа", ShapeType = "Start", X = 220, Y = 40, NextStep = 2 },
                new ChecklistItem { LineNumber = 2, TaskDescription = "Проверка комплектности товаров", ShapeType = "Condition", X = 220, Y = 150, NextStep = 3, NextStep2 = "1" },
                new ChecklistItem { LineNumber = 3, TaskDescription = "Упаковка и маркировка грузовых мест", ShapeType = "Activity", X = 220, Y = 260, NextStep = 4 },
                new ChecklistItem { LineNumber = 4, TaskDescription = "Передача в службу доставки", ShapeType = "Finish", X = 220, Y = 370, NextStep = 0 }
            }
        };

        Templates.Add(new ChecklistTemplateViewModel(sample1));
        Templates.Add(new ChecklistTemplateViewModel(sample2));
        SelectedTemplate = Templates.FirstOrDefault();
    }

    private void UpdateCommandStates()
    {
        (ConnectCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (RefreshTemplatesCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (RefreshTasksCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (RefreshAllCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CreateTemplateCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (DeleteTemplateCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CreateTaskCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CreateTaskForSelectedTemplateCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    public async Task ConnectAsync()
    {
        if (string.IsNullOrWhiteSpace(BaseUrl))
        {
            StatusMessage = "Введите URL публикации 1С!";
            return;
        }

        IsBusy = true;
        StatusMessage = "Проверка подключения к 1С...";

        try
        {
            _apiClient = new OneSApiClient(BaseUrl, Username, Password);
            await LoadAllAsync();
            IsConnected = true;
            StatusMessage = $"Подключено к 1С ({BaseUrl})";
        }
        catch (Exception ex)
        {
            IsConnected = false;
            StatusMessage = $"Ошибка подключения: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            UpdateCommandStates();
        }
    }

    public async Task SmartRefreshAllAsync()
    {
        await SmartRefreshTemplatesAsync();
        await SmartRefreshTasksAsync();
    }

    public async Task SmartRefreshTemplatesAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = "Обновление шаблонов регламентов...";

        try
        {
            if (_apiClient == null)
            {
                _apiClient = new OneSApiClient(BaseUrl, Username, Password);
            }

            try
            {
                var list = await _apiClient.GetChecklistTemplatesAsync();
                if (list != null && list.Any())
                {
                    Templates.Clear();
                    foreach (var t in list)
                    {
                        Templates.Add(new ChecklistTemplateViewModel(t));
                    }
                    IsConnected = true;
                    StatusMessage = $"Успешно обновлено: {Templates.Count} шаблонов из 1С.";
                    if (SelectedTemplate == null || !Templates.Any(t => t.Id == SelectedTemplate.Id))
                    {
                        SelectedTemplate = Templates.FirstOrDefault();
                    }
                    return;
                }
            }
            catch
            {
                // Сервер 1С пока недоступен или база пуста
            }

            // Автономный режим
            if (!Templates.Any())
            {
                LoadSampleTemplatesIfEmpty();
            }
            else
            {
                var cur = SelectedTemplate;
                SelectedTemplate = null;
                SelectedTemplate = cur ?? Templates.FirstOrDefault();
            }

            StatusMessage = IsConnected 
                ? $"Обновлено: {Templates.Count} шаблонов." 
                : $"Автономный режим: обновлено {Templates.Count} регламентов (сервер 1С по адресу {BaseUrl} не отвечает).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка обновления шаблонов: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            UpdateCommandStates();
        }
    }

    public async Task SmartRefreshTasksAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = "Обновление задач...";

        try
        {
            if (_apiClient == null)
            {
                _apiClient = new OneSApiClient(BaseUrl, Username, Password);
            }

            try
            {
                var list = await _apiClient.GetTasksAsync();
                if (list != null && list.Any())
                {
                    Tasks.Clear();
                    foreach (var t in list)
                    {
                        Tasks.Add(new TaskViewModel(t, () => _apiClient));
                    }
                    IsConnected = true;
                    StatusMessage = $"Успешно обновлено: {Tasks.Count} задач из 1С.";
                    if (SelectedTask == null || !Tasks.Any(t => t.Id == SelectedTask.Id))
                    {
                        SelectedTask = Tasks.FirstOrDefault();
                    }
                    return;
                }
            }
            catch
            {
                // Сервер недоступен
            }

            StatusMessage = IsConnected 
                ? $"Обновлено: {Tasks.Count} задач." 
                : $"Автономный режим: задачи обновлены ({Tasks.Count} задач).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка обновления задач: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            UpdateCommandStates();
        }
    }

    public async Task LoadAllAsync() => await SmartRefreshAllAsync();
    public async Task LoadTemplatesAsync() => await SmartRefreshTemplatesAsync();
    public async Task LoadTasksAsync() => await SmartRefreshTasksAsync();

    public async Task CreateTemplateAsync()
    {
        var dialog = new CreateChecklistDialog
        {
            Owner = Application.Current.MainWindow
        };

        if (dialog.ShowDialog() == true && dialog.ResultRequest != null)
        {
            if (_apiClient != null && IsConnected)
            {
                IsBusy = true;
                StatusMessage = "Отправка и создание шаблона в 1С...";

                try
                {
                    var created = await _apiClient.CreateChecklistTemplateAsync(dialog.ResultRequest);
                    var createdVm = new ChecklistTemplateViewModel(created);
                    Templates.Add(createdVm);
                    SelectedTemplate = createdVm;
                    StatusMessage = $"Шаблон «{created.Description}» успешно создан в 1С!";
                }
                catch (Exception ex)
                {
                    StatusMessage = $"Ошибка создания шаблона: {ex.Message}";
                    MessageBox.Show(ex.Message, "Ошибка 1С", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally
                {
                    IsBusy = false;
                    UpdateCommandStates();
                }
            }
            else
            {
                // Автономный режим (без 1С)
                var localModel = new ChecklistTemplate
                {
                    Id = Guid.NewGuid().ToString(),
                    Code = (Templates.Count + 1).ToString("D5"),
                    Description = dialog.ResultRequest.Description,
                    Items = dialog.ResultRequest.Items.Select((it, i) => new ChecklistItem
                    {
                        LineNumber = i + 1,
                        TaskDescription = it.TaskDescription,
                        ShapeType = it.ShapeType,
                        X = it.X,
                        Y = it.Y,
                        NextStep = it.NextStep,
                        NextStep2 = it.NextStep2,
                        NextStep3 = it.NextStep3,
                        NextStep4 = it.NextStep4
                    }).ToList()
                };

                var createdVm = new ChecklistTemplateViewModel(localModel);
                Templates.Add(createdVm);
                SelectedTemplate = createdVm;
                StatusMessage = $"Шаблон «{localModel.Description}» создан! Вы можете перетаскивать блоки и выгрузить XML для 1С.";
            }
        }
    }

    public async Task DeleteTemplateAsync()
    {
        if (SelectedTemplate == null) return;

        var result = MessageBox.Show(
            $"Вы уверены, что хотите удалить шаблон «{SelectedTemplate.Description}»?",
            "Удаление шаблона",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result != MessageBoxResult.Yes) return;

        if (_apiClient != null && IsConnected)
        {
            IsBusy = true;
            StatusMessage = "Удаление шаблона в 1С...";

            try
            {
                await _apiClient.DeleteChecklistTemplateAsync(SelectedTemplate.Id);
                Templates.Remove(SelectedTemplate);
                SelectedTemplate = Templates.FirstOrDefault();
                StatusMessage = "Шаблон успешно удален из 1С.";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Ошибка удаления: {ex.Message}";
                MessageBox.Show(ex.Message, "Ошибка 1С", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsBusy = false;
                UpdateCommandStates();
            }
        }
        else
        {
            Templates.Remove(SelectedTemplate);
            SelectedTemplate = Templates.FirstOrDefault();
            StatusMessage = "Шаблон удален локально.";
        }
    }

    public async Task CreateTaskAsync(string? templateId)
    {
        if (_apiClient == null) return;

        if (!Templates.Any())
        {
            MessageBox.Show("Сначала создайте хотя бы один шаблон чек-листа!", "Внимание", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new CreateTaskDialog(Templates, templateId)
        {
            Owner = Application.Current.MainWindow
        };

        if (dialog.ShowDialog() == true && dialog.ResultRequest != null)
        {
            IsBusy = true;
            StatusMessage = "Создание задачи сотруднику в 1С...";

            try
            {
                var created = await _apiClient.CreateTaskAsync(dialog.ResultRequest);
                var createdVm = new TaskViewModel(created, () => _apiClient);
                Tasks.Insert(0, createdVm);
                SelectedTask = createdVm;
                StatusMessage = $"Задача № {created.Number} («{created.Description}») успешно создана в 1С!";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Ошибка создания задачи: {ex.Message}";
                MessageBox.Show(ex.Message, "Ошибка 1С", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsBusy = false;
                UpdateCommandStates();
            }
        }
    }
}
