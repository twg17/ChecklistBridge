using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using ChecklistBridge.Core.Models;
using ChecklistBridge.Core.Services;

namespace ChecklistBridge.Wpf.ViewModels;

public class TaskViewModel : BaseViewModel
{
    private readonly ChecklistTask _model;
    private readonly Func<IOneSApiClient?> _clientProvider;

    public string Id => _model.Id;
    public string Number => _model.Number;
    public string Description => _model.Description;
    public string TemplateName => _model.ChecklistTemplate?.Description ?? "Не указан";

    private bool _conditionResult;
    public bool ConditionResult
    {
        get => _conditionResult;
        set
        {
            if (SetProperty(ref _conditionResult, value))
            {
                IsModified = true;
            }
        }
    }

    private bool _completed;
    public bool Completed
    {
        get => _completed;
        set
        {
            if (SetProperty(ref _completed, value))
            {
                OnPropertyChanged(nameof(StatusLabel));
                OnPropertyChanged(nameof(CompleteButtonText));
            }
        }
    }

    private string _resultNote = string.Empty;
    public string ResultNote
    {
        get => _resultNote;
        set
        {
            if (SetProperty(ref _resultNote, value))
            {
                IsModified = true;
                (SaveCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    private string _newStepText = string.Empty;
    public string NewStepText
    {
        get => _newStepText;
        set => SetProperty(ref _newStepText, value);
    }

    public string StatusLabel => Completed ? "✅ Завершена" : "⏳ В работе";
    public string CompleteButtonText => Completed ? "↺ Открыть заново" : "✓ Завершить задачу";

    private bool _isModified;
    public bool IsModified
    {
        get => _isModified;
        set => SetProperty(ref _isModified, value);
    }

    private bool _isSaving;
    public bool IsSaving
    {
        get => _isSaving;
        set => SetProperty(ref _isSaving, value);
    }

    private string _saveMessage = string.Empty;
    public string SaveMessage
    {
        get => _saveMessage;
        set => SetProperty(ref _saveMessage, value);
    }

    public ObservableCollection<TaskItemViewModel> ChecklistItems { get; }

    public string ProgressText => $"{ChecklistItems.Count(i => i.Completed)} / {ChecklistItems.Count} выполнено";

    public ICommand SaveCommand { get; }
    public ICommand ToggleCompleteCommand { get; }
    public ICommand AddStepCommand { get; }

    public TaskViewModel(ChecklistTask model, Func<IOneSApiClient?> clientProvider)
    {
        _model = model;
        _clientProvider = clientProvider;
        _completed = model.Completed;
        _conditionResult = model.ConditionResult;
        _resultNote = model.ResultNote ?? string.Empty;

        ChecklistItems = new ObservableCollection<TaskItemViewModel>(
            model.Checklist.Select(item => new TaskItemViewModel(item, OnItemStatusChanged))
        );

        SaveCommand = new RelayCommand(async () => await SaveAsync(null), () => !IsSaving && (IsModified || ChecklistItems.Any(i => i.IsModified)));
        ToggleCompleteCommand = new RelayCommand(async () => await SaveAsync(!Completed), () => !IsSaving);
        AddStepCommand = new RelayCommand(async () => await AddStepAsync(), () => !IsSaving);
    }

    private void OnItemStatusChanged()
    {
        IsModified = true;
        OnPropertyChanged(nameof(ProgressText));
        (SaveCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    public async Task AddStepAsync()
    {
        string text = (NewStepText ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text)) return;

        int nextLine = ChecklistItems.Any() ? ChecklistItems.Max(i => i.LineNumber) + 1 : 1;
        var item = new ChecklistTaskItem
        {
            LineNumber = nextLine,
            TaskDescription = text,
            ShapeType = "Activity",
            Comment = string.Empty,
            Completed = false
        };
        _model.Checklist.Add(item);
        ChecklistItems.Add(new TaskItemViewModel(item, OnItemStatusChanged));
        NewStepText = string.Empty;
        OnPropertyChanged(nameof(ProgressText));

        var client = _clientProvider();
        if (client != null)
        {
            try
            {
                await client.UpdateTaskAsync(Id, new UpdateTaskRequest { AddStepDescription = text });
                SaveMessage = "Пункт добавлен и сохранён!";
            }
            catch (Exception ex)
            {
                SaveMessage = $"Добавлено локально (сервер: {ex.Message})";
            }
        }
    }

    public async Task SaveAsync(bool? explicitCompleted = null)
    {
        var client = _clientProvider();
        if (client == null)
        {
            if (explicitCompleted.HasValue) Completed = explicitCompleted.Value;
            SaveMessage = "Нет подключения к серверу (сохранено в окне).";
            return;
        }

        IsSaving = true;
        SaveMessage = "Сохранение...";

        try
        {
            var req = new UpdateTaskRequest
            {
                ConditionResult = ConditionResult,
                Completed = explicitCompleted,
                ResultNote = ResultNote,
                Checklist = ChecklistItems.Select(i => new UpdateTaskItem
                {
                    LineNumber = i.LineNumber,
                    Completed = i.Completed,
                    Comment = i.Comment
                }).ToList()
            };

            await client.UpdateTaskAsync(Id, req);

            if (explicitCompleted.HasValue)
            {
                Completed = explicitCompleted.Value;
            }
            else if (ChecklistItems.Any())
            {
                Completed = ChecklistItems.All(i => i.Completed);
            }

            foreach (var it in ChecklistItems)
            {
                it.IsModified = false;
            }
            IsModified = false;
            SaveMessage = Completed ? "Задача завершена и сохранена!" : "Успешно сохранено!";
        }
        catch (Exception ex)
        {
            SaveMessage = $"Ошибка: {ex.Message}";
        }
        finally
        {
            IsSaving = false;
            (SaveCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }
    }
}
