using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using ChecklistBridge.Core.Models;

namespace ChecklistBridge.Core.Services;

public static class XmlDiagramExporter
{
    public static string GenerateXml(string description, IEnumerable<ChecklistItem> items)
    {
        return GenerateInternal(description, items.Select(it => (
            it.LineNumber,
            it.TaskDescription,
            it.Role,
            it.ShapeType,
            it.X,
            it.Y,
            it.NextStep,
            it.NextStep2,
            it.NextStep3,
            it.NextStep4
        )));
    }

    public static string GenerateXml(string description, IEnumerable<ChecklistItemDto> items)
    {
        return GenerateInternal(description, items.Select(it => (
            it.LineNumber,
            it.TaskDescription,
            it.Role ?? string.Empty,
            it.ShapeType,
            it.X,
            it.Y,
            it.NextStep,
            it.NextStep2,
            it.NextStep3,
            it.NextStep4
        )));
    }

    public static string GenerateXml(ChecklistTemplate template)
    {
        return GenerateXml(template.Description, template.Items);
    }

    private static string GenerateInternal(string description, IEnumerable<(int LineNumber, string TaskDescription, string Role, string ShapeType, decimal X, decimal Y, decimal NextStep, string NextStep2, string NextStep3, string NextStep4)> items)
    {
        var list = items.ToList();
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine($"<Diagram Name=\"{SecurityElement.Escape(description ?? "Регламент")}\">");

        int count = list.Count;
        for (int i = 0; i < count; i++)
        {
            var item = list[i];
            int id = item.LineNumber > 0 ? item.LineNumber : (i + 1);

            string shapeLower = (item.ShapeType ?? "").ToLowerInvariant();
            bool isFinish = shapeLower.Contains("finish") || shapeLower.Contains("заверш") || shapeLower.Contains("end") || shapeLower.Contains("конец");
            bool isCond = shapeLower.Contains("condition") || shapeLower.Contains("услов") || shapeLower.Contains("decision") || shapeLower.Contains("решен");
            bool isStart = shapeLower.Contains("start") || shapeLower.Contains("старт") || shapeLower.Contains("начал");

            string standardType = isStart ? "Start" : (isFinish ? "Finish" : (isCond ? "Condition" : "Activity"));

            string nextId = "-1";
            if (!isFinish && item.NextStep > 0)
            {
                nextId = ((int)item.NextStep).ToString();
            }

            string text = SecurityElement.Escape(item.TaskDescription ?? "");
            decimal x = item.X > 0 ? item.X : 220m;
            decimal y = item.Y > 0 ? item.Y : (40 + (id - 1) * 110);

            sb.Append($"  <Node Id=\"{id}\" Type=\"{standardType}\" X=\"{x}\" Y=\"{y}\" NextId=\"{nextId}\"");

            if (!string.IsNullOrWhiteSpace(item.Role))
            {
                sb.Append($" Role=\"{SecurityElement.Escape(item.Role)}\"");
            }
            if (!isFinish && !string.IsNullOrWhiteSpace(item.NextStep2))
            {
                sb.Append($" NextId2=\"{SecurityElement.Escape(item.NextStep2)}\"");
            }
            if (!isFinish && !string.IsNullOrWhiteSpace(item.NextStep3))
            {
                sb.Append($" NextId3=\"{SecurityElement.Escape(item.NextStep3)}\"");
            }
            if (!isFinish && !string.IsNullOrWhiteSpace(item.NextStep4))
            {
                sb.Append($" NextId4=\"{SecurityElement.Escape(item.NextStep4)}\"");
            }

            sb.AppendLine($">{text}</Node>");
        }

        sb.AppendLine("</Diagram>");
        return sb.ToString();
    }
}
