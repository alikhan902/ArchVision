using System;
using ArchVision.Application.Interfaces;
using ArchVision.Domain.Models;

namespace ArchVision.Infrastructure.Exporters;

public sealed class PlantUmlExporter : IGraphExporter
{
    public string Export(ArchitectureGraph graph)
    {
        throw new NotImplementedException("PlantUML export has not been implemented.");
    }
}
