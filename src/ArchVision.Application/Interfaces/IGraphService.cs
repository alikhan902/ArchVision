using System.Threading;
using System.Threading.Tasks;
using ArchVision.Domain.Models;

namespace ArchVision.Application.Interfaces;

public interface IGraphService
{
    Task<ArchitectureGraph> BuildAsync(string projectPath, CancellationToken cancellationToken = default);
}
