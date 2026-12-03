using System.Text.Json.Serialization;

namespace ChecklistBridge.Core.Models;

public class ChecklistItem
{
    [JsonPropertyName("lineNumber")]
    public int LineNumber { get; set; }

    [JsonPropertyName("taskDescription")]
    public string TaskDescription { get; set; } = string.Empty;

    [JsonPropertyName("role")]
    public string Role { get; set; } = string.Empty;

    [JsonPropertyName("shapeType")]
    public string ShapeType { get; set; } = string.Empty;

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
