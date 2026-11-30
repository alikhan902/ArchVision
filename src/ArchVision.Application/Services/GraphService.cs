using System.Threading;
using System.Threading.Tasks;
using ArchVision.Application.Interfaces;
using ArchVision.Domain.Models;

namespace ArchVision.Application.Services;

public sealed class GraphService(IProjectAnalyzer analyzer) : IGraphService
{
    public Task<ArchitectureGraph> BuildAsync(string projectPath, CancellationToken cancellationToken = default)
    {
        return analyzer.AnalyzeAsync(projectPath, cancellationToken);
    }
}
