using System;
using System.Collections.Generic;
using ArchVision.Application.Interfaces;
using ArchVision.Domain.Models;

namespace ArchVision.Infrastructure.Layout;

public sealed class MsaglLayoutService : IGraphLayoutService
{
    public IReadOnlyDictionary<string, (double X, double Y)> CalculateLayout(ArchitectureGraph graph)
    {
        throw new NotImplementedException("MSAGL graph layout has not been implemented.");
    }
}
