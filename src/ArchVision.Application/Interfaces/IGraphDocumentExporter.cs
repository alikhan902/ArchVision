using ArchVision.Domain.Models;

namespace ArchVision.Application.Interfaces;

public interface IGraphDocumentExporter
{
    string Export(GraphDocument document);
}
