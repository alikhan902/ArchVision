using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ArchVision.Application.Interfaces;
using ArchVision.Application.Localization;
using ArchVision.Application.Services;
using ArchVision.Domain.Models;
using ArchVision.Domain.Enums;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArchVision.Desktop.ViewModels;

public sealed partial class MainViewModel(
    IGraphService graphService, VisualizationService visualizationService, IGraphDocumentExporter exporter,
    ITypeAnalyzer typeService, IGraphImporter importer, IArchitectureReviewer reviewer) : ViewModelBase
{
    private CancellationTokenSource? analysis;
    private GraphWorkspace? workspace;
    private GraphSnapshot? overview;
    private ReviewViewModel? review;

    public ReviewViewModel? GetReview() =>
        CanOpen && workspace is { Root.Nodes.Count: > 0 }
            ? review ??= new ReviewViewModel(workspace, reviewer)
            : null;
    private readonly GraphSnapshot?[] tabs = new GraphSnapshot?[3];
    private readonly ArchitectureNode?[] selections = new ArchitectureNode?[3];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBack))]
    public partial int SelectedTab { get; set; }

    public bool ShowBack => OpenedProject is not null && SelectedTab == 0;

    partial void OnSelectedTabChanged(int oldValue, int newValue)
    {
        if (IsAnalyzing || IsSingleGraph || Graph is null || newValue < 0)
            return;
        if (oldValue >= 0)
        {
            tabs[oldValue] = Graph;
            selections[oldValue] = SelectedNode;
        }
        if (tabs[newValue] is { } cached)
            Show(cached, selections[newValue]);
        else if (newValue > 0)
            _ = AnalyzeAsync(null, null, oldValue);
    }

    private void Show(GraphSnapshot snapshot, ArchitectureNode? selection)
    {
        Error = null;
        SelectedNode = null;
        Graph = snapshot;
        SelectedNode = selection ?? snapshot.Graph.Nodes.FirstOrDefault();
        UpdateSummary(snapshot);
    }

    public void RefreshLanguage()
    {
        Error = null;
        if (Graph is null)
            Status = Texts.Get("Initial");
        else
            UpdateSummary(Graph);

        // Update the detail template even when the selected node has not changed.
        Details = null;
        OnSelectedNodeChanged(SelectedNode);
    }

    private void UpdateSummary(GraphSnapshot snapshot)
    {
        var graph = snapshot.Graph;
        if (snapshot.SingleGraphFile is { } file)
        {
            var label = graph.Nodes.FirstOrDefault()?.Type switch
            {
                NodeType.Project => Texts.Get("Projects"),
                NodeType.Namespace => Texts.Get("Namespaces"),
                NodeType.Type => Texts.Get("Types"),
                _ => Texts.Get("Nodes")
            };
            Status = Texts.Get("SingleSummary", file, label, graph.Nodes.Count, graph.Edges.Count);
            return;
        }
        Status = SelectedTab switch
        {
            2 => Texts.Get("NamespaceSummary", graph.Nodes.Count, graph.Edges.Count),
            1 => Texts.Get("LayerSummary", graph.Nodes.Count, graph.Edges.Count),
            _ when OpenedProject is null => Texts.Get("ProjectSummary", graph.Nodes.Count, graph.Edges.Count),
            _ => Texts.Get("TypeSummary", OpenedProject.Name, graph.Nodes.Count, graph.Edges.Count)
        };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBack))]
    public partial ArchitectureNode? OpenedProject { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSingleGraph))]
    [NotifyPropertyChangedFor(nameof(HasGraph))]
    [NotifyPropertyChangedFor(nameof(HasNodes))]
    [NotifyPropertyChangedFor(nameof(CanReview))]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    public partial GraphSnapshot? Graph { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpen))]
    [NotifyPropertyChangedFor(nameof(CanReview))]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    public partial bool IsAnalyzing { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = Texts.Get("Initial");

    [ObservableProperty]
    public partial string? Error { get; set; }

    [ObservableProperty]
    public partial ArchitectureNode? SelectedNode { get; set; }

    [ObservableProperty]
    public partial NodeDetails? Details { get; set; }

    public bool IsSingleGraph => Graph?.SingleGraphFile is not null;
    public bool HasGraph => Graph is not null;
    public bool HasNodes => Graph?.Graph.Nodes.Count > 0;
    public bool CanOpen => !IsAnalyzing;
    public bool CanReview => CanOpen && workspace?.Root.Nodes.Count > 0;
    public bool CanExport => HasGraph && !IsAnalyzing && (!IsSingleGraph || HasNodes);

    public Task OpenProjectAsync(string path) => AnalyzeAsync(path, null);

    public Task OpenJsonAsync(Stream stream, string fileName) => AnalyzeAsync(fileName, null, json: stream);

    public Task OpenTypesAsync(ArchitectureNode project) =>
        !IsSingleGraph && SelectedTab == 0 && project.Type == NodeType.Project && Graph is not null && OpenedProject is null
            ? AnalyzeAsync(project.Id, project)
            : Task.CompletedTask;

    [RelayCommand]
    private void BackToProjects()
    {
        if (overview is null || IsAnalyzing)
            return;

        var snapshot = overview;
        var selected = OpenedProject;
        overview = null;
        OpenedProject = null;
        Show(snapshot, selected);
    }

    private async Task AnalyzeAsync(string? path, ArchitectureNode? project, int previousTab = 0, Stream? json = null)
    {
        if (IsAnalyzing)
            return;

        using var cancellation = new CancellationTokenSource();
        analysis = cancellation;
        IsAnalyzing = true;
        Error = null;
        var tab = SelectedTab;
        Status = json is not null ? Texts.Get("Opening", path)
            : path is not null ? Texts.Get("Analyzing", Path.GetFileName(path))
            : tab == 2 ? Texts.Get("AnalyzingSpaces") : Texts.Get("AnalyzingLayers");

        try
        {
            var current = workspace;
            var snapshot = await Task.Run(async () =>
            {
                var token = cancellation.Token;
                ArchitectureGraph graph;
                if (json is not null)
                {
                    current = new GraphWorkspace(await importer.ImportAsync(json, token));
                    graph = current.Root;
                }
                else if (project is not null)
                    graph = await current!.ProjectTypesAsync(project.Id, token);
                else if (path is not null)
                {
                    graph = await graphService.BuildAsync(path, token);
                    current = new GraphWorkspace(graph, typeService);
                }
                else
                    graph = tab == 2 ? await current!.NamespacesAsync(token) : await current!.CrossLayerAsync(token);

                return new GraphSnapshot(graph, visualizationService.CalculateLayout(graph))
                {
                    SingleGraphFile = current.IsSingleGraph ? path : null
                };
            }, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (path is null)
            {
                tabs[tab] = snapshot;
                Show(snapshot, null);
                return;
            }

            if (project is null)
            {
                workspace = current;
                review = null;
                SelectedTab = 0;
                Array.Clear(tabs);
                Array.Clear(selections);
            }
            overview = project is null ? null : Graph;
            OpenedProject = project;
            if (json is not null || project is not null)
            {
                Show(snapshot, null);
                return;
            }
            var selectedPath = Path.GetFullPath(path);
            Show(snapshot, snapshot.Graph.Nodes.FirstOrDefault(node => string.Equals(node.Id, selectedPath,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Status = json is null ? Texts.Get("AnalysisCanceled") : Texts.Get("OpenCanceled");
        }
        catch (Exception error)
        {
            Error = error.Message;
            Status = json is null ? Texts.Get("AnalysisFailed") : Texts.Get("LoadFailed");
        }
        finally
        {
            if (path is null && tabs[tab] is null)
                SelectedTab = previousTab;
            analysis = null;
            IsAnalyzing = false;
        }
    }

    public void CancelAnalysis() => analysis?.Cancel();

    public async Task<string?> GetGraphJsonAsync()
    {
        if (!CanExport || workspace is not { } current)
            return null;

        using var cancellation = new CancellationTokenSource();
        analysis = cancellation;
        IsAnalyzing = true;
        Error = null;
        var previousStatus = Status;
        Status = Texts.Get("Preparing");
        var progress = new Progress<string>(message =>
        {
            if (analysis == cancellation)
                Status = message;
        });
        try
        {
            var token = cancellation.Token;
            var json = await Task.Run(async () =>
            {
                var document = await current.CreateDocumentAsync(token, progress);
                token.ThrowIfCancellationRequested();
                return exporter.Export(document);
            }, token);
            token.ThrowIfCancellationRequested();
            Status = previousStatus;
            return json;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Status = Texts.Get("ExportCanceled");
        }
        catch (Exception error)
        {
            Status = Texts.Get("ExportFailed");
            Error = error.Message;
        }
        finally
        {
            analysis = null;
            IsAnalyzing = false;
        }
        return null;
    }

    partial void OnSelectedNodeChanged(ArchitectureNode? value)
    {
        if (value is null || Graph is null)
        {
            Details = null;
            return;
        }

        Details = Graph.DetailsFor(value);
    }
}

public sealed class GraphSnapshot
{
    private readonly ILookup<string, RelatedNode> outgoing;
    private readonly ILookup<string, RelatedNode> incoming;
    public string? SingleGraphFile { get; init; }
    public ArchitectureGraph Graph { get; }
    public IReadOnlyDictionary<string, (double X, double Y)> Positions { get; }

    public GraphSnapshot(ArchitectureGraph graph, IReadOnlyDictionary<string, (double X, double Y)> positions)
    {
        Graph = graph;
        Positions = positions;
        var nodes = graph.Nodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
        outgoing = graph.Edges.ToLookup(edge => edge.SourceId, edge => new RelatedNode(nodes[edge.TargetId], edge.Dependencies));
        incoming = graph.Edges.ToLookup(edge => edge.TargetId, edge => new RelatedNode(nodes[edge.SourceId], edge.Dependencies));
    }

    public NodeDetails DetailsFor(ArchitectureNode node) =>
        new(node, outgoing[node.Id].Distinct().ToArray(), incoming[node.Id].Distinct().ToArray());
}

public sealed record NodeDetails(
    ArchitectureNode Project, IReadOnlyList<RelatedNode> References, IReadOnlyList<RelatedNode> ReferencedBy)
{
    public string Name => GraphLabels.Name(Project);
    public string OutgoingTitle => Texts.Get("Outgoing", References.Count);
    public string IncomingTitle => Texts.Get("Incoming", ReferencedBy.Count);
}

public sealed record RelatedNode(ArchitectureNode Node, IReadOnlyList<TypeDependency>? Dependencies)
{
    public string Name => GraphLabels.Name(Node);
    public bool HasDependencies => Dependencies is { Count: > 0 };
    public string Summary => $"{Name} ({Dependencies?.Count})";
    public string Description => Dependencies is null ? string.Empty : string.Join("\n\n",
        Dependencies.Select(d => $"{d.Source}\n↓ {GraphLabels.Dependency(d.Type)}\n{d.Target}"));
}

internal static class GraphLabels
{
    public static string Dependency(DependencyType type) => type switch
    {
        DependencyType.Inheritance => Texts.Get("Inheritance"),
        DependencyType.Implementation => Texts.Get("Implementation"),
        _ => Texts.Get("Reference")
    };

    public static string Name(ArchitectureNode node)
    {
        if (node.Type == NodeType.Namespace && node.Name == "(global)")
            return Texts.Get("Global");
        if (node.Type != NodeType.Type)
            return node.Name;

        var parts = node.Name.Split(' ', 2);
        if (parts.Length < 2)
            return node.Name;
        return parts[0] switch
        {
            "class" => Texts.Get("Class", parts[1]),
            "interface" => Texts.Get("Interface", parts[1]),
            "struct" => Texts.Get("Struct", parts[1]),
            "record" => Texts.Get("Record", parts[1]),
            _ => node.Name
        };
    }
}
