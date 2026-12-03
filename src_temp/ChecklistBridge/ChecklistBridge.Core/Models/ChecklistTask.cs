using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ChecklistBridge.Core.Models;

public class ChecklistTask
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("completed")]
    public bool Completed { get; set; }

    [JsonPropertyName("conditionResult")]
    public bool ConditionResult { get; set; }

    [JsonPropertyName("resultNote")]
    public string ResultNote { get; set; } = string.Empty;

    [JsonPropertyName("checklistTemplate")]
    public TemplateReference? ChecklistTemplate { get; set; }

    [JsonPropertyName("checklist")]
    public List<ChecklistTaskItem> Checklist { get; set; } = new();
}
