using System.Threading;
using System.Threading.Tasks;
using ArchVision.Domain.Models;

namespace ArchVision.Application.Interfaces;

public interface ITypeAnalyzer : IProjectAnalyzer
{
    Task<ArchitectureGraph> AnalyzeAcrossProjectsAsync(ArchitectureGraph projects, CancellationToken cancellationToken);
    Task<ArchitectureGraph> AnalyzeNamespacesAsync(ArchitectureGraph projects, CancellationToken cancellationToken);
}
