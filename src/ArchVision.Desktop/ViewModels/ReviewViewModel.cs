using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ArchVision.Application.Interfaces;
using ArchVision.Application.Localization;
using ArchVision.Application.Services;
using ArchVision.Application.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArchVision.Desktop.ViewModels;

public sealed partial class ReviewViewModel(GraphWorkspace workspace, IArchitectureReviewer reviewer) : ViewModelBase
{
    private CancellationTokenSource? active;
    public string Model => reviewer.Model;
    public bool IsSingle => workspace.IsSingleGraph;

    [ObservableProperty] public partial string? Question { get; set; }
    [ObservableProperty] public partial string? Report { get; private set; }
    [ObservableProperty] public partial string? Status { get; private set; }
    [ObservableProperty] public partial bool Busy { get; private set; }
    [ObservableProperty] public partial ArchitectureSummary? Summary { get; private set; }

    public void Cancel() => active?.Cancel();

    public async Task PrepareAsync()
    {
        if (Busy || Summary is not null)
            return;

        using var operation = new CancellationTokenSource();
        active = operation;
        Busy = true;
        Status = Texts.Get("AiPreparing");
        try
        {
            var progress = new Progress<string>(message =>
            {
                if (active == operation)
                    Status = message;
            });
            var token = operation.Token;
            var summary = await Task.Run(async () =>
            {
                var document = await workspace.CreateDocumentAsync(token, progress);
                return ArchitectureSummary.Build(document, token);
            }, token);
            token.ThrowIfCancellationRequested();
            Summary = summary;
            Status = null;
        }
        catch (OperationCanceledException)
        {
            Status = Texts.Get("AnalysisCanceled");
        }
        catch (Exception ex)
        {
            Status = Texts.Get("AiPrepareFailed", ex.Message);
        }
        finally
        {
            active = null;
            Busy = false;
        }
    }

    public async Task<bool> SendAsync(string? apiKey)
    {
        if (Busy || Summary is null)
            return false;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            Status = Texts.Get("AiKeyError");
            return false;
        }

        using var operation = new CancellationTokenSource();
        active = operation;
        Busy = true;
        Status = Texts.Get("AiSending");
        try
        {
            var progress = new Progress<string>(message =>
            {
                if (active == operation)
                    Status = message;
            });
            var result = await reviewer.ReviewAsync(Summary, Question?.Trim() ?? "", apiKey, operation.Token, progress);
            operation.Token.ThrowIfCancellationRequested();
            Report = result;
            Status = null;
            return true;
        }
        catch (OperationCanceledException)
        {
            Status = Texts.Get(operation.IsCancellationRequested ? "AnalysisCanceled" : "AiTimeout");
        }
        catch (HttpRequestException)
        {
            Status = Texts.Get("AiNetwork");
        }
        catch (InvalidOperationException ex)
        {
            Status = ex.Message;
        }
        catch (JsonException)
        {
            Status = Texts.Get("AiInvalidResponse");
        }
        catch (Exception)
        {
            Status = Texts.Get("AiUnexpected");
        }
        finally
        {
            active = null;
            Busy = false;
        }
        return false;
    }
}
