using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ArchVision.Domain.Models;

// Keep Nodes and Edges at the root so older readers can still display the overview.
public sealed record GraphDocument(
    IReadOnlyList<ArchitectureNode> Nodes,
    IReadOnlyList<ArchitectureEdge> Edges,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GraphViews? Views = null);

public sealed record GraphViews(
    IReadOnlyDictionary<string, ArchitectureGraph> ProjectTypes,
    ArchitectureGraph CrossLayer,
    ArchitectureGraph Namespaces);
