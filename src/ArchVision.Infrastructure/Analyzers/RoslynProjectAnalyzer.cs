using System;
using System.Threading;
using System.Threading.Tasks;
using ArchVision.Application.Interfaces;
using ArchVision.Domain.Models;

namespace ArchVision.Infrastructure.Analyzers;

public sealed class RoslynProjectAnalyzer : IProjectAnalyzer
{
    public Task<ArchitectureGraph> AnalyzeAsync(string projectPath, CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException("Roslyn project analysis has not been implemented.");
    }
}
