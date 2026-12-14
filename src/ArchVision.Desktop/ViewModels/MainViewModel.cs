using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ArchVision.Application.Interfaces;
using ArchVision.Application.Services;
using ArchVision.Domain.Models;
using ArchVision.Domain.Enums;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArchVision.Desktop.ViewModels;

public sealed partial class MainViewModel(
    IGraphService graphService, VisualizationService visualizationService, IGraphExporter exporter,
    ITypeAnalyzer typeService) : ViewModelBase
{
    private CancellationTokenSource? analysis;
    private GraphSnapshot? overview;
    private readonly GraphSnapshot?[] tabs = new GraphSnapshot?[3];
    private readonly ArchitectureNode?[] selections = new ArchitectureNode?[3];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBack))]
    public partial int SelectedTab { get; set; }

    public bool ShowBack => OpenedProject is not null && SelectedTab == 0;

    partial void OnSelectedTabChanged(int oldValue, int newValue)
    {
        if (IsAnalyzing || Graph is null || newValue < 0)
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
        var graph = snapshot.Graph;
        Status = SelectedTab switch
        {
            2 => $"Пространств имён — {graph.Nodes.Count} · Зависимостей — {graph.Edges.Count}",
            1 => $"Типов — {graph.Nodes.Count} · Межслойных связей — {graph.Edges.Count}",
            _ when OpenedProject is null => $"Проектов — {graph.Nodes.Count} · Зависимостей — {graph.Edges.Count}",
            _ => $"{OpenedProject.Name} · Типов — {graph.Nodes.Count} · Связей — {graph.Edges.Count}"
        };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBack))]
    public partial ArchitectureNode? OpenedProject { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGraph))]
    [NotifyPropertyChangedFor(nameof(HasNodes))]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    public partial GraphSnapshot? Graph { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpen))]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    public partial bool IsAnalyzing { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Откройте папку с проектами C#.";

    [ObservableProperty]
    public partial string? Error { get; set; }

    [ObservableProperty]
    public partial ArchitectureNode? SelectedNode { get; set; }

    [ObservableProperty]
    public partial NodeDetails? Details { get; set; }

    public bool HasGraph => Graph is not null;
    public bool HasNodes => Graph?.Graph.Nodes.Count > 0;
    public bool CanOpen => !IsAnalyzing;
    public bool CanExport => Graph?.Graph.Nodes.Count > 0 && !IsAnalyzing;

    public Task OpenProjectAsync(string path) => AnalyzeAsync(path, null);

    public Task OpenTypesAsync(ArchitectureNode project) =>
        SelectedTab == 0 && project.Type == NodeType.Project && Graph is not null && OpenedProject is null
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

    private async Task AnalyzeAsync(string? path, ArchitectureNode? project, int previousTab = 0)
    {
        if (IsAnalyzing)
            return;

        using var cancellation = new CancellationTokenSource();
        analysis = cancellation;
        IsAnalyzing = true;
        Error = null;
        var tab = SelectedTab;
        Status = path is not null ? $"Анализируем «{Path.GetFileName(path)}»…"
            : tab == 2 ? "Анализируем связи пространств имён…" : "Анализируем связи между слоями…";

        try
        {
            var projects = overview ?? tabs[0] ?? Graph;
            var snapshot = await Task.Run(async () =>
            {
                var token = cancellation.Token;
                var graph = await (path switch
                {
                    null when tab == 2 => typeService.AnalyzeNamespacesAsync(projects!.Graph, token),
                    null => typeService.AnalyzeAcrossProjectsAsync(projects!.Graph, token),
                    _ when project is null => graphService.BuildAsync(path, token),
                    _ => typeService.AnalyzeAsync(path, token)
                });
                return new GraphSnapshot(graph, visualizationService.CalculateLayout(graph));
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
                SelectedTab = 0;
                Array.Clear(tabs);
                Array.Clear(selections);
            }
            overview = project is null ? null : Graph;
            OpenedProject = project;
            var selectedPath = Path.GetFullPath(path);
            Show(snapshot, snapshot.Graph.Nodes.FirstOrDefault(node => string.Equals(node.Id, selectedPath,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Status = "Анализ отменён.";
        }
        catch (Exception error)
        {
            Error = error.Message;
            Status = "Не удалось проанализировать проект.";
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

    public string? GetGraphJson() => Graph is { } snapshot ? exporter.Export(snapshot.Graph) : null;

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
    public string OutgoingTitle => $"Зависит от ({References.Count})";
    public string IncomingTitle => $"Используется в ({ReferencedBy.Count})";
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
        DependencyType.Inheritance => "наследование",
        DependencyType.Implementation => "реализация интерфейса",
        _ => "использование"
    };

    public static string Name(ArchitectureNode node)
    {
        if (node.Type == NodeType.Namespace && node.Name == "(global)")
            return "Глобальное пространство имён";
        if (node.Type != NodeType.Type)
            return node.Name;

        var parts = node.Name.Split(' ', 2);
        if (parts.Length < 2)
            return node.Name;
        return parts[0] switch
        {
            "class" => $"класс {parts[1]}",
            "interface" => $"интерфейс {parts[1]}",
            "struct" => $"структура {parts[1]}",
            "record" => $"запись {parts[1]}",
            _ => node.Name
        };
    }
}
