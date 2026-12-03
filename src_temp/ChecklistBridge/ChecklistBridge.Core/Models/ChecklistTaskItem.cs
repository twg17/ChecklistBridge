using System.Text.Json.Serialization;

namespace ChecklistBridge.Core.Models;

public class ChecklistTaskItem
{
    [JsonPropertyName("lineNumber")]
    public int LineNumber { get; set; }

    [JsonPropertyName("taskDescription")]
    public string TaskDescription { get; set; } = string.Empty;

    [JsonPropertyName("shapeType")]
    public string ShapeType { get; set; } = "Activity";

    [JsonPropertyName("comment")]
    public string Comment { get; set; } = string.Empty;

    [JsonPropertyName("completed")]
    public bool Completed { get; set; }
}
