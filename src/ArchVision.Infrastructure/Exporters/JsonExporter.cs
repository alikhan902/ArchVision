using System.Text.Json;
using ArchVision.Application.Interfaces;
using ArchVision.Domain.Models;

namespace ArchVision.Infrastructure.Exporters;

public sealed class JsonExporter : IGraphExporter
{
    public string Export(ArchitectureGraph graph)
    {
        return JsonSerializer.Serialize(graph);
    }
}
