using System.Collections.Generic;
using System.Linq;
using System.Windows;
using ChecklistBridge.Core.Models;
using ChecklistBridge.Wpf.ViewModels;

namespace ChecklistBridge.Wpf.Views;

public partial class CreateTaskDialog : Window
{
    public CreateTaskRequest? ResultRequest { get; private set; }

    private const string CustomModeId = "__CUSTOM__";

    public CreateTaskDialog(IEnumerable<ChecklistTemplateViewModel> templates, string? defaultTemplateId = null)
    {
        InitializeComponent();

        var customOption = new ChecklistTemplateViewModel(new ChecklistTemplate
        {
            Id = CustomModeId,
            Description = "— Своя задача (вписать пункты вручную) —"
        });

        var list = new List<ChecklistTemplateViewModel> { customOption };
        list.AddRange(templates);
        TemplateComboBox.ItemsSource = list;

        if (!string.IsNullOrEmpty(defaultTemplateId) && list.Any(t => t.Id == defaultTemplateId))
        {
            TemplateComboBox.SelectedValue = defaultTemplateId;
        }
        else if (list.Count > 1)
        {
            TemplateComboBox.SelectedIndex = 1;
        }
        else
        {
            TemplateComboBox.SelectedIndex = 0;
        }
    }

    private void TemplateComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (CustomStepsPanel == null) return;
        bool isCustom = (TemplateComboBox.SelectedValue as string) == CustomModeId;
        CustomStepsPanel.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        string desc = TaskDescriptionBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(desc))
        {
            MessageBox.Show("Введите описание задачи!", "Внимание", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string? templateId = TemplateComboBox.SelectedValue as string;
        if (string.IsNullOrWhiteSpace(templateId))
        {
            MessageBox.Show("Выберите шаблон или режим создания задачи!", "Внимание", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var customItems = new List<string>();
        if (templateId == CustomModeId)
        {
            customItems = CustomStepsBox.Text
                .Split(new[] { "\r\n", "\n" }, System.StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .ToList();
            if (customItems.Count == 0)
            {
                customItems.Add(desc);
            }
        }

        ResultRequest = new CreateTaskRequest
        {
            Description = desc,
            TemplateId = templateId == CustomModeId ? string.Empty : templateId,
            ResultNote = ResultNoteBox.Text.Trim(),
            CustomItems = customItems
        };

        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
