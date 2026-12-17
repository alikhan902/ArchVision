using System.Text.Json.Serialization;
using ArchVision.Domain.Enums;

namespace ArchVision.Domain.Models;

public sealed record ArchitectureNode(string Id, string Name, NodeType Type)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProjectName { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LayerName { get; init; }

    [JsonIgnore]
    public string? DisplayLayer => LayerName ?? ProjectName;
}
