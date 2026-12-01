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
        var positions = new Dictionary<string, (double X, double Y)>(StringComparer.Ordinal);
        var rowsByColumn = new Dictionary<int, int>();
        var pending = new Queue<(string Id, int Column)>();

        var targets = graph.Edges.Select(edge => edge.TargetId).ToHashSet(StringComparer.Ordinal);
        foreach (var node in graph.Nodes.OrderBy(node => targets.Contains(node.Id)))
        {
            pending.Enqueue((node.Id, 0));
            while (pending.TryDequeue(out var entry))
            {
                var row = rowsByColumn.GetValueOrDefault(entry.Column);
                if (!positions.TryAdd(entry.Id, (entry.Column, row)))
                    continue;

                rowsByColumn[entry.Column] = row + 1;
                foreach (var target in outgoing[entry.Id])
                    pending.Enqueue((target, entry.Column + 1));
            }
        }

        return positions;
    }
}
