using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using ChecklistBridge.Core.Models;
using ChecklistBridge.Wpf.ViewModels;

namespace ChecklistBridge.Wpf.Views;

public partial class CreateChecklistDialog : Window
{
    public ChecklistTemplateViewModel ViewModel { get; }
    public CreateChecklistRequest? ResultRequest { get; private set; }
    public UpdateChecklistRequest? ResultUpdateRequest { get; private set; }
    public bool IsEditMode { get; }

    public CreateChecklistDialog() : this(null)
    {
    }

    public CreateChecklistDialog(ChecklistTemplateViewModel? existingTemplate)
    {
        InitializeComponent();

        IsEditMode = existingTemplate != null;

        if (IsEditMode && existingTemplate != null)
        {
            Title = $"Редактирование регламента: {existingTemplate.Description}";
            DescriptionBox.Text = existingTemplate.Description;
            SaveButton.Content = "💾 Сохранить изменения";

            // Клонируем элементы для независимого редактирования
            var clonedTemplate = new ChecklistTemplate
            {
                Id = existingTemplate.Id,
                Code = existingTemplate.Code,
                Description = existingTemplate.Description,
                Items = existingTemplate.Items.Select(i => new ChecklistItem
                {
                    LineNumber = i.LineNumber,
                    TaskDescription = i.TaskDescription,
                    ShapeType = i.ShapeType,
                    X = i.X,
                    Y = i.Y,
                    NextStep = i.NextStep,
                    NextStep2 = i.NextStep2,
                    NextStep3 = i.NextStep3,
                    NextStep4 = i.NextStep4
                }).ToList()
            };

            ViewModel = new ChecklistTemplateViewModel(clonedTemplate);
        }
        else
        {
            Title = "Конструктор нового шаблона бизнес-процесса";
            DescriptionBox.Text = "Новый регламент бизнес-процесса";
            SaveButton.Content = "✓ Создать шаблон";

            var newTemplate = new ChecklistTemplate
            {
                Description = "Новый регламент бизнес-процесса",
                Items = new List<ChecklistItem>
                {
                    new ChecklistItem { LineNumber = 1, TaskDescription = "Старт процесса", ShapeType = "Start", X = 220, Y = 40, NextStep = 2 },
                    new ChecklistItem { LineNumber = 2, TaskDescription = "Проверка параметров", ShapeType = "Condition", X = 220, Y = 150, NextStep = 3, NextStep2 = "1" },
                    new ChecklistItem { LineNumber = 3, TaskDescription = "Выполнить регламент", ShapeType = "Activity", X = 220, Y = 260, NextStep = 4 },
                    new ChecklistItem { LineNumber = 4, TaskDescription = "Завершить работу", ShapeType = "Finish", X = 220, Y = 370, NextStep = 0 }
                }
            };

            ViewModel = new ChecklistTemplateViewModel(newTemplate);
        }

        GraphEditor.DataContext = ViewModel;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        string desc = DescriptionBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(desc))
        {
            MessageBox.Show("Введите наименование регламента!", "Внимание", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Подготавливаем элементы DTO
        var itemsDto = ViewModel.Items.Select((it, idx) => new ChecklistItemDto
        {
            LineNumber = idx + 1,
            TaskDescription = it.TaskDescription,
            ShapeType = it.ShapeType,
            X = it.X > 0 ? it.X : 220,
            Y = it.Y > 0 ? it.Y : (40 + idx * 110),
            NextStep = it.NextStep,
            NextStep2 = it.NextStep2,
            NextStep3 = it.NextStep3,
            NextStep4 = it.NextStep4
        }).ToList();

        if (IsEditMode)
        {
            ResultUpdateRequest = new UpdateChecklistRequest
            {
                Description = desc,
                Items = itemsDto
            };
        }
        else
        {
            ResultRequest = new CreateChecklistRequest
            {
                Description = desc,
                Items = itemsDto
            };
        }

        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
