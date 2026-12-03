using ChecklistBridge.Core.Models;

namespace ChecklistBridge.Wpf.ViewModels;

public class TaskItemViewModel : BaseViewModel
{
    private readonly ChecklistTaskItem _model;
    private bool _completed;
    private string _comment;

    public int LineNumber => _model.LineNumber;
    public string TaskDescription => _model.TaskDescription;
    public string ShapeType => _model.ShapeType;

    public string Comment
    {
        get => _comment;
        set
        {
            if (SetProperty(ref _comment, value))
            {
                _model.Comment = value;
                IsModified = true;
                _onItemChanged?.Invoke();
            }
        }
    }

    public bool Completed
    {
        get => _completed;
        set
        {
            if (SetProperty(ref _completed, value))
            {
                _model.Completed = value;
                IsModified = true;
                _onItemChanged?.Invoke();
            }
        }
    }

    private bool _isModified;
    public bool IsModified
    {
        get => _isModified;
        set => SetProperty(ref _isModified, value);
    }

    private readonly System.Action? _onItemChanged;

    public TaskItemViewModel(ChecklistTaskItem model, System.Action? onItemChanged = null)
    {
        _model = model;
        _completed = model.Completed;
        _comment = model.Comment ?? string.Empty;
        _onItemChanged = onItemChanged;
    }
}
