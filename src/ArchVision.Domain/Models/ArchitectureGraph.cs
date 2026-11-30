using System.Collections.Generic;

namespace ArchVision.Domain.Models;

public sealed record ArchitectureGraph(
    IReadOnlyList<ArchitectureNode> Nodes,
    IReadOnlyList<ArchitectureEdge> Edges);
