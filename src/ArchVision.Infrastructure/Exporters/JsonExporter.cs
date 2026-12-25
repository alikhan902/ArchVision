using System.Text.Json;
using ArchVision.Application.Interfaces;
using ArchVision.Domain.Models;

namespace ArchVision.Infrastructure.Exporters;

public sealed class JsonExporter : IGraphExporter, IGraphDocumentExporter
{
    public string Export(GraphDocument document) => JsonSerializer.Serialize(document);

    public string Export(ArchitectureGraph graph)
    {
        return JsonSerializer.Serialize(graph);
    }
}
