using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ArchVision.Application.Interfaces;
using ArchVision.Application.Localization;
using ArchVision.Domain.Models;

namespace ArchVision.Application.Services;

// The desktop serializes analysis and export operations for each workspace.
public sealed class GraphWorkspace
{
    private readonly ITypeAnalyzer? analyzer;
    private readonly Dictionary<string, ArchitectureGraph> projectTypes = new(StringComparer.Ordinal);
    private ArchitectureGraph? crossLayer;
    private ArchitectureGraph? namespaces;

    public ArchitectureGraph Root { get; }
    public bool IsSingleGraph => analyzer is null && crossLayer is null;

    public GraphWorkspace(ArchitectureGraph projects, ITypeAnalyzer analyzer)
    {
        Root = projects;
        this.analyzer = analyzer;
    }

    public GraphWorkspace(GraphDocument document)
    {
        Root = new ArchitectureGraph(document.Nodes, document.Edges);
        if (document.Views is not { } views)
            return;

        projectTypes = new(views.ProjectTypes, StringComparer.Ordinal);
        crossLayer = views.CrossLayer;
        namespaces = views.Namespaces;
    }

    // Imported project IDs are opaque keys, never paths to analyze.
    private ITypeAnalyzer Analyzer => analyzer ??
        throw new InvalidOperationException(Texts.Get("MissingGraph"));

    public async Task<ArchitectureGraph> ProjectTypesAsync(string id, CancellationToken token)
    {
        if (projectTypes.TryGetValue(id, out var graph))
            return graph;
        return projectTypes[id] = await Analyzer.AnalyzeAsync(id, token);
    }

    public async Task<ArchitectureGraph> CrossLayerAsync(CancellationToken token) =>
        crossLayer ??= await Analyzer.AnalyzeAcrossProjectsAsync(Root, token);

    public async Task<ArchitectureGraph> NamespacesAsync(CancellationToken token) =>
        namespaces ??= await Analyzer.AnalyzeNamespacesAsync(Root, token);

    public async Task<GraphDocument> CreateDocumentAsync(CancellationToken token, IProgress<string>? progress = null)
    {
        if (IsSingleGraph)
            return new GraphDocument(Root.Nodes, Root.Edges);

        // Each Roslyn analysis already uses multiple workers. Keep only one compilation set active.
        foreach (var project in Root.Nodes)
        {
            token.ThrowIfCancellationRequested();
            if (projectTypes.ContainsKey(project.Id))
                continue;
            progress?.Report(Texts.Get("BuildingTypes", project.Name));
            await ProjectTypesAsync(project.Id, token);
        }
        token.ThrowIfCancellationRequested();
        progress?.Report(Texts.Get("BuildingLayers"));
        var layers = await CrossLayerAsync(token);
        token.ThrowIfCancellationRequested();
        progress?.Report(Texts.Get("BuildingSpaces"));
        var spaces = await NamespacesAsync(token);
        return new GraphDocument(Root.Nodes, Root.Edges, new GraphViews(projectTypes, layers, spaces));
    }
}
