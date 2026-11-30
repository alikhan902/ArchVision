using System.Collections.Generic;
using ArchVision.Application.Interfaces;
using ArchVision.Domain.Models;

namespace ArchVision.Application.Services;

public sealed class VisualizationService(IGraphLayoutService layoutService)
{
    public IReadOnlyDictionary<string, (double X, double Y)> CalculateLayout(ArchitectureGraph graph)
    {
        return layoutService.CalculateLayout(graph);
    }
}
