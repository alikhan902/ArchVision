using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using ArchVision.Domain.Models;

namespace ArchVision.Application.Models;

// A bounded, user-previewable projection. Graph IDs may contain absolute paths.
public sealed record ArchitectureSummary(string Text, bool IsPartial)
{
    public static ArchitectureSummary Build(GraphDocument document, CancellationToken token = default)
    {
        var text = new StringBuilder();
        var partial = false;
        var root = new ArchitectureGraph(document.Nodes, document.Edges);
        if (document.Views is not { } views)
        {
            Append("Single graph", root, 24000);
        }
        else
        {
            Append("Project references", root, 5000);
            Append("Namespaces", views.Namespaces, 5000);
            Append("Cross-layer types", views.CrossLayer, 7000);
            var remaining = 24000 - text.Length;
            foreach (var project in document.Nodes)
            {
                if (text.Length >= 23500)
                {
                    partial = true;
                    break;
                }
                Append($"Types in {Label(project.Name)}", views.ProjectTypes[project.Id],
                    Math.Min(24000 - text.Length, Math.Max(500, remaining / document.Nodes.Count)));
            }
        }
        return new(text.ToString(), partial);

        void Append(string title, ArchitectureGraph graph, int budget)
        {
            token.ThrowIfCancellationRequested();
            var end = text.Length + budget;
            text.AppendLine($"[{title}] {graph.Nodes.Count} nodes, {graph.Edges.Count} edges");
            var degree = graph.Nodes.ToDictionary(n => n.Id, _ => (In: 0, Out: 0));
            foreach (var edge in graph.Edges)
            {
                token.ThrowIfCancellationRequested();
                var source = degree[edge.SourceId];
                degree[edge.SourceId] = (source.In, source.Out + 1);
                var target = degree[edge.TargetId];
                degree[edge.TargetId] = (target.In + 1, target.Out);
            }

            // Keep highly connected nodes first and reserve room for their actual links.
            var numbers = new Dictionary<string, int>();
            var nodeLimit = end - Math.Min(budget / 2, graph.Edges.Count * 32);
            foreach (var node in graph.Nodes.OrderByDescending(n => degree[n.Id].In + degree[n.Id].Out))
            {
                token.ThrowIfCancellationRequested();
                var (incoming, outgoing) = degree[node.Id];
                var group = node.DisplayLayer is { } layer ? $" ({Label(layer)})" : "";
                var line = $"{numbers.Count + 1} {node.Type} {Label(node.Name)}{group} in={incoming} out={outgoing}";
                if (text.Length + line.Length + 2 > nodeLimit)
                {
                    partial = true;
                    break;
                }
                numbers.Add(node.Id, numbers.Count + 1);
                text.AppendLine(line);
            }

            foreach (var edge in graph.Edges)
            {
                token.ThrowIfCancellationRequested();
                if (!numbers.TryGetValue(edge.SourceId, out var from) || !numbers.TryGetValue(edge.TargetId, out var to))
                    continue;

                var count = edge.Dependencies is { Count: > 0 } links ? $" ({links.Count} type links)" : "";
                var line = $"{from} -> {to} {edge.Type}{count}";
                if (text.Length + line.Length + 2 > end)
                {
                    partial = true;
                    break;
                }
                text.AppendLine(line);
            }
        }
    }

    private static string Label(string value)
    {
        if (value.Contains('/') || value.Contains('\\') || value.Contains("sk-or-", StringComparison.OrdinalIgnoreCase))
            return "[redacted]";
        return new string(value.Take(100).Select(c => char.IsControl(c) ? ' ' : c).ToArray());
    }
}
