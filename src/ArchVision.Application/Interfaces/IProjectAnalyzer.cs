using System.Threading;
using System.Threading.Tasks;
using ArchVision.Domain.Models;

namespace ArchVision.Application.Interfaces;

public interface IProjectAnalyzer
{
    Task<ArchitectureGraph> AnalyzeAsync(string projectPath, CancellationToken cancellationToken = default);
}
