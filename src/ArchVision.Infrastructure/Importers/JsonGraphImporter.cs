using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ArchVision.Application.Interfaces;
using ArchVision.Application.Localization;
using ArchVision.Domain.Models;
using ArchVision.Domain.Enums;

namespace ArchVision.Infrastructure.Importers;

public sealed class JsonGraphImporter : IGraphImporter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<GraphDocument> ImportAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        GraphDocument? document;
        try
        {
            document = await JsonSerializer.DeserializeAsync<GraphDocument>(stream, Options, cancellationToken);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException(Texts.Get("InvalidJson"), error);
        }

        if (document is null)
            throw new InvalidDataException(Texts.Get("NoGraph"));

        var views = document.Views;
        Validate(new ArchitectureGraph(document.Nodes, document.Edges),
            views is null ? null : NodeType.Project, cancellationToken);
        if (views is null)
            return document;

        if (views.ProjectTypes is null || views.ProjectTypes.Count != document.Nodes.Count)
            throw new InvalidDataException(Texts.Get("InvalidViews"));
        foreach (var project in document.Nodes)
        {
            if (!views.ProjectTypes.TryGetValue(project.Id, out var types))
                throw new InvalidDataException(Texts.Get("MissingTypes", project.Name));
            Validate(types, NodeType.Type, cancellationToken);
        }
        Validate(views.CrossLayer, NodeType.Type, cancellationToken);
        Validate(views.Namespaces, NodeType.Namespace, cancellationToken);
        return document;
    }

    private static void Validate(ArchitectureGraph? graph, NodeType? expected, CancellationToken cancellationToken)
    {
        if (graph?.Nodes is null || graph.Edges is null)
            throw new InvalidDataException(Texts.Get("MissingData"));

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (node is null || string.IsNullOrWhiteSpace(node.Id) || string.IsNullOrWhiteSpace(node.Name)
                || !Enum.IsDefined(node.Type) || node.Type != (expected ?? graph.Nodes[0].Type))
                throw new InvalidDataException(Texts.Get("InvalidNode"));
            if (!ids.Add(node.Id))
                throw new InvalidDataException(Texts.Get("DuplicateId", node.Id));
        }

        foreach (var edge in graph.Edges)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (edge is null || !Enum.IsDefined(edge.Type))
                throw new InvalidDataException(Texts.Get("InvalidEdge"));
            if (!ids.Contains(edge.SourceId) || !ids.Contains(edge.TargetId))
                throw new InvalidDataException(Texts.Get("MissingEndpoint", edge.SourceId, edge.TargetId));
            if (edge.Dependencies is null)
                continue;
            foreach (var dependency in edge.Dependencies)
                if (dependency is null || string.IsNullOrWhiteSpace(dependency.Source)
                    || string.IsNullOrWhiteSpace(dependency.Target) || !Enum.IsDefined(dependency.Type))
                    throw new InvalidDataException(Texts.Get("InvalidDetails"));
        }
    }
}
