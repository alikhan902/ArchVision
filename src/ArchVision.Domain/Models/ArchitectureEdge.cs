using ArchVision.Domain.Enums;

namespace ArchVision.Domain.Models;

public sealed record ArchitectureEdge(string SourceId, string TargetId, DependencyType Type);
