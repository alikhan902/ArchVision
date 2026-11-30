using ArchVision.Domain.Enums;

namespace ArchVision.Domain.Models;

public sealed record ArchitectureNode(string Id, string Name, NodeType Type);
