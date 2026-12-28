using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ArchVision.Application.Localization;
using ArchVision.Application.Models;
using ArchVision.Application.Services;
using ArchVision.Desktop.ViewModels;
using ArchVision.Domain.Enums;
using ArchVision.Domain.Models;
using ArchVision.Infrastructure.AI;
using Xunit;

namespace ArchVision.UnitTests;

public sealed class ArchitectureReviewTests
{
    private static GraphDocument Sample() => new(
        [new("/private/A.csproj", "A", NodeType.Project), new("opaque-id", "B", NodeType.Project)],
        [new("/private/A.csproj", "opaque-id", DependencyType.Reference)]);

    [Fact]
    public void FullGraphUsesLocalNumbersAndDoesNotSendPathsOrNestedRawDetails()
    {
        var graph = Sample();
        var types = new ArchitectureGraph([new("t", "class Service", NodeType.Type)], []);
        var spaces = new ArchitectureGraph(
            [new("n", "Api", NodeType.Namespace), new("m", @"C:\private\file", NodeType.Namespace)],
            [new("n", "m", DependencyType.Reference)
                { Dependencies = [new("/private/code.cs", "secret-detail", DependencyType.Reference)] }]);
        var views = new GraphViews(new Dictionary<string, ArchitectureGraph>
        {
            [graph.Nodes[0].Id] = types, [graph.Nodes[1].Id] = types
        }, types, spaces);
        var summary = ArchitectureSummary.Build(graph with { Views = views });
        Assert.False(summary.IsPartial);
        Assert.Contains("1 Project A in=0 out=1", summary.Text);
        Assert.Contains("2 Project B in=1 out=0", summary.Text);
        Assert.Contains("1 -> 2 Reference", summary.Text);
        Assert.Contains("class Service", summary.Text);
        Assert.Contains("[Types in B]", summary.Text);
        Assert.Contains("[Namespaces]", summary.Text);
        Assert.Contains("[Cross-layer types]", summary.Text);
        Assert.DoesNotContain("private", summary.Text);
        Assert.DoesNotContain("opaque-id", summary.Text);
        Assert.DoesNotContain("secret-detail", summary.Text);
    }

    [Fact]
    public void LargeGraphIsBoundedAndKeepsHub()
    {
        var nodes = Enumerable.Range(0, 4000).Select(i => new ArchitectureNode(i.ToString(), $"N{i}", NodeType.Type)).ToArray();
        var edges = nodes[..^1].Select(n => new ArchitectureEdge(n.Id, nodes[^1].Id, DependencyType.Reference)).ToArray();
        var summary = ArchitectureSummary.Build(new GraphDocument(nodes, edges));
        Assert.True(summary.IsPartial);
        Assert.True(summary.Text.Length <= 24000);
        Assert.Contains("1 Type N3999 in=3999 out=0", summary.Text);
        Assert.Contains("2 -> 1 Reference", summary.Text);
    }

    [Fact]
    public async Task OnlyExplicitSendContactsOpenRouterAndKeyStaysInHeader()
    {
        var calls = 0;
        using var http = new HttpClient(new Handler(async (request, token) =>
        {
            calls++;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://openrouter.ai/api/v1/chat/completions", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer example-key", request.Headers.Authorization!.ToString());
            var body = await request.Content!.ReadAsStringAsync(token);
            Assert.DoesNotContain("example-key", body);
            using var json = JsonDocument.Parse(body);
            Assert.Equal("openrouter/free", json.RootElement.GetProperty("model").GetString());
            var user = json.RootElement.GetProperty("messages")[1];
            using var data = JsonDocument.Parse(user.GetProperty("content").GetString()!);
            Assert.Equal("Почему A зависит от B?", data.RootElement.GetProperty("question").GetString());
            Assert.Equal(ArchitectureSummary.Build(Sample()).Text, data.RootElement.GetProperty("graph").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"content":"A -> B"}}]}""")
            };
        }));
        var vm = new ReviewViewModel(new GraphWorkspace(Sample()), new OpenRouterReviewer(http));
        await vm.PrepareAsync();
        Assert.True(vm.IsSingle);
        Assert.False(await vm.SendAsync(null));
        vm.Question = "example-key";
        Assert.False(await vm.SendAsync("example-key"));
        Assert.Equal(Texts.Get("AiKeyInQuestion"), vm.Status);
        Assert.Equal(0, calls);
        vm.Question = "Почему A зависит от B?";
        Assert.True(await vm.SendAsync(@"OPENROUTER_API_KEY=example-key\"));
        Assert.Equal(1, calls);
        Assert.Equal("A -> B", vm.Report);
        Assert.False(vm.Busy);
    }

    [Theory]
    [InlineData(401, "AiKeyError")]
    [InlineData(402, "AiCredits")]
    [InlineData(429, "AiRate")]
    [InlineData(503, "AiUnavailable")]
    [InlineData(200, "AiRate")]
    public async Task DoesNotExposeProviderErrorDetails(int status, string message)
    {
        using var http = new HttpClient(new Handler((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new StringContent("""{"error":{"code":429,"message":"private data"}}""")
        })));
        var vm = new ReviewViewModel(new GraphWorkspace(Sample()), new OpenRouterReviewer(http));
        await vm.PrepareAsync();
        Assert.False(await vm.SendAsync("test"));
        Assert.Equal(Texts.Get(message), vm.Status);
        Assert.Null(vm.Report);
        Assert.False(vm.Busy);
    }

    [Fact]
    public async Task CancellationStopsRequestAndDisallowsConcurrentSend()
    {
        using var http = new HttpClient(new Handler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage();
        }));
        var vm = new ReviewViewModel(new GraphWorkspace(Sample()), new OpenRouterReviewer(http));
        await vm.PrepareAsync();
        var task = vm.SendAsync("test");
        Assert.True(vm.Busy);
        Assert.False(await vm.SendAsync("test"));
        vm.Cancel();
        Assert.False(await task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(vm.Busy);
        Assert.Equal(Texts.Get("AnalysisCanceled"), vm.Status);
    }

    [Fact]
    public async Task FreeRouterRetriesEmptyLengthResponseWithMoreRoomForReport()
    {
        var limits = new List<int>();
        using var http = new HttpClient(new Handler(async (request, token) =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var body = json.RootElement;
            limits.Add(body.GetProperty("max_tokens").GetInt32());
            Assert.Equal("openrouter/free", body.GetProperty("model").GetString());
            Assert.True(body.GetProperty("reasoning").GetProperty("max_tokens").GetInt32() < limits[^1]);
            return Reply(limits.Count == 1
                ? """{"choices":[{"finish_reason":"length","message":{"content":"","reasoning":"private"}}]}"""
                : """{"choices":[{"finish_reason":"stop","message":{"content":"A -> B"}}]}""");
        }));
        var reviewer = new OpenRouterReviewer(http);
        var report = await reviewer.ReviewAsync(ArchitectureSummary.Build(Sample()), "", "test", default);
        Assert.Equal("A -> B", report);
        Assert.Equal(2, limits.Count);
        Assert.True(limits[1] > limits[0]);
    }

    [Theory]
    [InlineData("openrouter/free", 2)]
    [InlineData("vendor/model", 1)]
    public async Task EmptyResponseHasBoundedRetriesOnlyForFreeRouter(string model, int attempts)
    {
        var calls = 0;
        using var http = new HttpClient(new Handler((_, _) =>
        {
            calls++;
            return Task.FromResult(Reply("""{"choices":[{"message":{"content":null,"reasoning":"private"}}]}"""));
        }));
        var vm = new ReviewViewModel(new GraphWorkspace(Sample()), new OpenRouterReviewer(http, model));
        await vm.PrepareAsync();
        Assert.False(await vm.SendAsync("test"));
        Assert.Equal(attempts, calls);
        Assert.Equal(Texts.Get("AiEmpty"), vm.Status);
        Assert.Null(vm.Report);
    }

    [Fact]
    public async Task CancellationDuringRetryDelayPreventsSecondSend()
    {
        var calls = 0;
        using var http = new HttpClient(new Handler((_, _) =>
        {
            calls++;
            return Task.FromResult(Reply("""{"choices":[]}"""));
        }));
        var vm = new ReviewViewModel(new GraphWorkspace(Sample()), new OpenRouterReviewer(http));
        await vm.PrepareAsync();
        var pending = vm.SendAsync("test");
        vm.Cancel();
        Assert.False(await pending);
        Assert.Equal(1, calls);
        Assert.Equal(Texts.Get("AnalysisCanceled"), vm.Status);
    }

    [Fact]
    public async Task ReadsVisibleTextPartsFromNextChoiceAndFlagsTruncation()
    {
        using var http = new HttpClient(new Handler((_, _) => Task.FromResult(Reply("""
            {"choices":[
              {"message":{"content":" "}},
              {"finish_reason":"length","message":{"content":[
                {"type":"reasoning","text":"private"},
                {"type":"text","text":"A -> "},
                {"type":"output_text","text":"B"}
              ]}}
            ]}
            """))));
        var result = await new OpenRouterReviewer(http).ReviewAsync(ArchitectureSummary.Build(Sample()), "", "test", default);
        Assert.Equal("A -> B\n\n" + Texts.Get("AiLength"), result);
    }

    [Theory]
    [InlineData("not json", "AiInvalidResponse")]
    [InlineData("{}", "AiInvalidResponse")]
    [InlineData("""{"choices":[{"finish_reason":"content_filter"}]}""", "AiRefused")]
    [InlineData("""{"choices":[{"message":{"content":null,"refusal":"private"}}]}""", "AiRefused")]
    [InlineData("""{"choices":[{"error":{"code":"429","message":"private"}}]}""", "AiRate")]
    [InlineData("""{"choices":[{"finish_reason":"error"}]}""", "AiProviderError")]
    [InlineData("""{"error":{"code":"upstream_failure"}}""", "AiProviderError")]
    public async Task DistinguishesUnusableRepliesWithoutRetryOrRawBody(string body, string message)
    {
        var calls = 0;
        using var http = new HttpClient(new Handler((_, _) =>
        {
            calls++;
            return Task.FromResult(Reply(body));
        }));
        var vm = new ReviewViewModel(new GraphWorkspace(Sample()), new OpenRouterReviewer(http));
        await vm.PrepareAsync();
        Assert.False(await vm.SendAsync("test"));
        Assert.Equal(1, calls);
        Assert.Equal(Texts.Get(message), vm.Status);
        Assert.Null(vm.Report);
    }

    private static HttpResponseMessage Reply(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }
}
