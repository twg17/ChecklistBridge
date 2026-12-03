using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ChecklistBridge.Core.Models;

public class CreateChecklistRequest
{
    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("items")]
    public List<ChecklistItemDto> Items { get; set; } = new();
}

public class UpdateChecklistRequest
{
    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("items")]
    public List<ChecklistItemDto>? Items { get; set; }
}

public class ChecklistItemDto
{
    [JsonPropertyName("lineNumber")]
    public int LineNumber { get; set; }

    [JsonPropertyName("taskDescription")]
    public string TaskDescription { get; set; } = string.Empty;

    [JsonPropertyName("role")]
    public string? Role { get; set; }

    [JsonPropertyName("shapeType")]
    public string ShapeType { get; set; } = "Activity";

    [JsonPropertyName("x")]
    public decimal X { get; set; }

    [JsonPropertyName("y")]
    public decimal Y { get; set; }

    [JsonPropertyName("nextStep")]
    public decimal NextStep { get; set; }

    [JsonPropertyName("nextStep2")]
    public string NextStep2 { get; set; } = string.Empty;

    [JsonPropertyName("nextStep3")]
    public string NextStep3 { get; set; } = string.Empty;

    [JsonPropertyName("nextStep4")]
    public string NextStep4 { get; set; } = string.Empty;
}

public class CreateTaskRequest
{
    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("templateId")]
    public string TemplateId { get; set; } = string.Empty;

    [JsonPropertyName("resultNote")]
    public string? ResultNote { get; set; }

    [JsonPropertyName("customItems")]
    public List<string>? CustomItems { get; set; }
}
