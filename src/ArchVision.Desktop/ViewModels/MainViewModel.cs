using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ArchVision.Application.Interfaces;
using ArchVision.Application.Services;
using ArchVision.Domain.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArchVision.Desktop.ViewModels;

public sealed partial class MainViewModel(
    IGraphService graphService, VisualizationService visualizationService, IGraphExporter exporter) : ViewModelBase
{
    private CancellationTokenSource? analysis;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGraph))]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    public partial GraphSnapshot? Graph { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpen))]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    public partial bool IsAnalyzing { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Open a C# project to get started.";

    [ObservableProperty]
    public partial string? Error { get; set; }

    [ObservableProperty]
    public partial ArchitectureNode? SelectedNode { get; set; }

    [ObservableProperty]
    public partial NodeDetails? Details { get; set; }

    public bool HasGraph => Graph is not null;
    public bool CanOpen => !IsAnalyzing;
    public bool CanExport => HasGraph && !IsAnalyzing;

    public async Task OpenProjectAsync(string path)
    {
        if (IsAnalyzing)
            return;

        using var cancellation = new CancellationTokenSource();
        analysis = cancellation;
        IsAnalyzing = true;
        Error = null;
        Status = $"Analyzing {Path.GetFileName(path)}…";

        try
        {
            var graph = await Task.Run(() => graphService.BuildAsync(path, cancellation.Token), cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            var snapshot = new GraphSnapshot(graph, visualizationService.CalculateLayout(graph));
            SelectedNode = null;
            Graph = snapshot;
            var selectedPath = Path.GetFullPath(path);
            SelectedNode = graph.Nodes.FirstOrDefault(node => string.Equals(node.Id, selectedPath,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                ?? graph.Nodes.FirstOrDefault();
            Status = $"{graph.Nodes.Count} projects · {graph.Edges.Count} dependencies";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Status = "Analysis canceled.";
        }
        catch (Exception error)
        {
            Error = error.Message;
            Status = "Could not analyze the project.";
        }
        finally
        {
            analysis = null;
            IsAnalyzing = false;
        }
    }

    public void CancelAnalysis() => analysis?.Cancel();

    public string? GetGraphJson() => Graph is { } snapshot ? exporter.Export(snapshot.Graph) : null;

    partial void OnSelectedNodeChanged(ArchitectureNode? value)
    {
        if (value is null || Graph is null)
        {
            Details = null;
            return;
        }

        var graph = Graph.Graph;
        var outgoing = graph.Edges.Where(edge => edge.SourceId == value.Id).Select(edge => edge.TargetId)
            .ToHashSet(StringComparer.Ordinal);
        var incoming = graph.Edges.Where(edge => edge.TargetId == value.Id).Select(edge => edge.SourceId)
            .ToHashSet(StringComparer.Ordinal);
        Details = new NodeDetails(value, graph.Nodes.Where(node => outgoing.Contains(node.Id)).ToArray(),
            graph.Nodes.Where(node => incoming.Contains(node.Id)).ToArray());
    }
}

public sealed record GraphSnapshot(
    ArchitectureGraph Graph, IReadOnlyDictionary<string, (double X, double Y)> Positions);

public sealed record NodeDetails(
    ArchitectureNode Project, IReadOnlyList<ArchitectureNode> References, IReadOnlyList<ArchitectureNode> ReferencedBy);
