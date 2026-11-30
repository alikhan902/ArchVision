using System.Collections.Generic;
using ArchVision.Domain.Models;

namespace ArchVision.Application.Interfaces;

public interface IGraphLayoutService
{
    IReadOnlyDictionary<string, (double X, double Y)> CalculateLayout(ArchitectureGraph graph);
}
