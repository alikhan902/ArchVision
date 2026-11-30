using ArchVision.Domain.Models;

namespace ArchVision.Application.Interfaces;

public interface IGraphExporter
{
    string Export(ArchitectureGraph graph);
}
