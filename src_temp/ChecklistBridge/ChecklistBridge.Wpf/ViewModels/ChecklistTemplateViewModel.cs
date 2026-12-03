using System.Collections.ObjectModel;
using ChecklistBridge.Core.Models;

namespace ChecklistBridge.Wpf.ViewModels;

public class ChecklistTemplateViewModel : BaseViewModel
{
    public ChecklistTemplate Model { get; }

    public string Id => Model.Id;
    public string Code => Model.Code;
    public string Description => Model.Description;

    public ObservableCollection<ChecklistItem> Items { get; }

    public ChecklistTemplateViewModel(ChecklistTemplate model)
    {
        Model = model;
        Items = new ObservableCollection<ChecklistItem>(model.Items);
    }
}
