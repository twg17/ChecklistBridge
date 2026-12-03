using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ChecklistBridge.Core.Models;

public class UpdateTaskRequest
{
    [JsonPropertyName("conditionResult")]
    public bool? ConditionResult { get; set; }

    [JsonPropertyName("completed")]
    public bool? Completed { get; set; }

    [JsonPropertyName("resultNote")]
    public string? ResultNote { get; set; }

    [JsonPropertyName("addStepDescription")]
    public string? AddStepDescription { get; set; }

    [JsonPropertyName("checklist")]
    public List<UpdateTaskItem>? Checklist { get; set; }
}

public class UpdateTaskItem
{
    [JsonPropertyName("lineNumber")]
    public int LineNumber { get; set; }

    [JsonPropertyName("completed")]
    public bool? Completed { get; set; }

    [JsonPropertyName("comment")]
    public string? Comment { get; set; }

    [JsonPropertyName("taskDescription")]
    public string? TaskDescription { get; set; }
}

public class ApiResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("error")]
    public bool Error { get; set; }
}
