using System;
using System.Collections.Generic;
using System.Linq;
using ArchVision.Application.Interfaces;
using ArchVision.Domain.Models;

namespace ArchVision.Infrastructure.Layout;

public sealed class LayeredGraphLayoutService : IGraphLayoutService
{
    public IReadOnlyDictionary<string, (double X, double Y)> CalculateLayout(ArchitectureGraph graph)
    {
        var outgoing = graph.Edges.ToLookup(edge => edge.SourceId, edge => edge.TargetId);
        var incoming = graph.Edges.ToLookup(edge => edge.TargetId, edge => edge.SourceId);
        var positions = new Dictionary<string, (double X, double Y)>(StringComparer.Ordinal);
        var pending = new Queue<string>();
        // Cells are about three times wider than tall. Fill neighbouring columns in alternating directions.
        var columns = Math.Max(1, (int)Math.Round(Math.Sqrt(graph.Nodes.Count / 2.8)));
        if (graph.Nodes.Count > 1)
            columns = Math.Max(2, columns);
        var rows = (int)Math.Ceiling((double)graph.Nodes.Count / columns);

        foreach (var node in graph.Nodes.OrderBy(node => incoming.Contains(node.Id)))
        {
            pending.Enqueue(node.Id);
            while (pending.TryDequeue(out var id))
            {
                if (positions.ContainsKey(id))
                    continue;

                var column = positions.Count / rows;
                var row = positions.Count % rows;
                positions.Add(id, (column, column % 2 == 0 ? row : rows - row - 1));
                foreach (var neighbor in outgoing[id].Concat(incoming[id]))
                    if (!positions.ContainsKey(neighbor))
                        pending.Enqueue(neighbor);
            }
        }

        return positions;
    }
}
