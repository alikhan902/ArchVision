using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ArchVision.Domain.Models;

namespace ArchVision.Application.Interfaces;

public interface IGraphImporter
{
    Task<GraphDocument> ImportAsync(Stream stream, CancellationToken cancellationToken = default);
}
