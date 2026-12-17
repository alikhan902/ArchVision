using System.Collections.Generic;
using System.Text.Json.Serialization;
using ArchVision.Domain.Enums;

namespace ArchVision.Domain.Models;

public sealed record ArchitectureEdge(string SourceId, string TargetId, DependencyType Type)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TypeDependency>? Dependencies { get; init; }
}

public sealed record TypeDependency(string Source, string Target, DependencyType Type);
