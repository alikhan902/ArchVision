using System.IO;
using System.Text;
using System.Threading.Tasks;
using ArchVision.Application.Services;
using ArchVision.Infrastructure.Analyzers;
using ArchVision.Domain.Enums;
using ArchVision.Domain.Models;
using ArchVision.Infrastructure.Exporters;
using ArchVision.Infrastructure.Importers;
using Xunit;

namespace ArchVision.IntegrationTests;

public sealed class JsonGraphImporterTests
{
    [Theory]
    [InlineData(NodeType.Project)]
    [InlineData(NodeType.Type)]
    [InlineData(NodeType.Namespace)]
    public async Task RestoresExportedGraph(NodeType kind)
    {
        var source = new ArchitectureNode("A", "Источник", kind)
        {
            ProjectName = kind == NodeType.Type ? "Api" : null,
            LayerName = kind == NodeType.Type ? "Controllers" : null
        };
        var edge = new ArchitectureEdge("A", "B", DependencyType.Reference)
        {
            Dependencies = kind == NodeType.Namespace
                ? [new TypeDependency("A.Service", "B.IService", DependencyType.Implementation)]
                : null
        };
        var graph = new ArchitectureGraph([source, new ArchitectureNode("B", "Цель", kind)], [edge]);
        var exporter = new JsonExporter();
        var json = exporter.Export(graph);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var restored = await new JsonGraphImporter().ImportAsync(stream);
        Assert.Equal(json, exporter.Export(restored));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("""{"Nodes":[null],"Edges":[]}""")]
    [InlineData("""{"Nodes":[{"Id":"X","Name":"X","Type":99}],"Edges":[]}""")]
    [InlineData("""{"Nodes":[{"Id":"X","Name":"X","Type":0},{"Id":"X","Name":"Y","Type":0}],"Edges":[]}""")]
    [InlineData("""{"Nodes":[],"Edges":[{"SourceId":"X","TargetId":"Y","Type":0}]}""")]
    public async Task RejectsInvalidGraph(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        await Assert.ThrowsAsync<InvalidDataException>(() => new JsonGraphImporter().ImportAsync(stream));
    }

    [Fact]
    public async Task ExportsUnopenedViewsAndRestoresThemWithoutSources()
    {
        var folder = Directory.CreateTempSubdirectory("ArchVision export ");
        var path = Path.Combine(folder.FullName, "Demo.csproj");
        var exporter = new JsonExporter();
        string json;
        try
        {
            File.WriteAllText(path, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(folder.FullName, "Demo.cs"), """
                namespace Contracts { public interface IService {} }
                namespace App {
                    public class Service : Contracts.IService {}
                    public class Client(Service service) {}
                }
                """);
            var projects = await new MsBuildProjectAnalyzer().AnalyzeAsync(folder.FullName);
            var workspace = new GraphWorkspace(projects, new RoslynProjectAnalyzer());
            json = exporter.Export(await workspace.CreateDocumentAsync(default));
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var restored = new GraphWorkspace(await new JsonGraphImporter().ImportAsync(stream));
        Assert.False(restored.IsSingleGraph);
        Assert.Equal(path, Assert.Single(restored.Root.Nodes).Id);
        Assert.Equal(2, (await restored.ProjectTypesAsync(path, default)).Edges.Count);
        Assert.Single((await restored.CrossLayerAsync(default)).Edges);
        var edge = Assert.Single((await restored.NamespacesAsync(default)).Edges);
        Assert.Equal("App", edge.SourceId);
        Assert.Equal("Contracts", edge.TargetId);
        Assert.Single(edge.Dependencies!);
        Assert.Equal(json, exporter.Export(await restored.CreateDocumentAsync(default)));
    }

    [Fact]
    public async Task RejectsMissingProjectView()
    {
        var empty = new ArchitectureGraph([], []);
        var document = new GraphDocument([new ArchitectureNode("A", "A", NodeType.Project)], [],
            new GraphViews(new System.Collections.Generic.Dictionary<string, ArchitectureGraph>(), empty, empty));
        await RejectsInvalidGraph(new JsonExporter().Export(document));
    }
}
