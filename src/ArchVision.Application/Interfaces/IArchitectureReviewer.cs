using System;
using System.Threading;
using System.Threading.Tasks;
using ArchVision.Application.Models;

namespace ArchVision.Application.Interfaces;

public interface IArchitectureReviewer
{
    string Model { get; }
    Task<string> ReviewAsync(ArchitectureSummary summary, string question, string apiKey, CancellationToken token,
        IProgress<string>? progress = null);
}
