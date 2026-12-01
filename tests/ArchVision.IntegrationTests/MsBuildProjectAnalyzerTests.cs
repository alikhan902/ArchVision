using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ArchVision.Application.Services;
using ArchVision.Domain.Enums;
using ArchVision.Domain.Models;
using ArchVision.Infrastructure.Analyzers;
using ArchVision.Infrastructure.Exporters;
using ArchVision.Infrastructure.Layout;
using Xunit;

namespace ArchVision.IntegrationTests;

public sealed class MsBuildProjectAnalyzerTests
{
    [Fact]
    public async Task EvaluatesTransitiveReferencesAndExportsGraphWithoutSolution()
    {
        var directory = Directory.CreateTempSubdirectory("ArchVision integration ");
        try
        {
            Directory.CreateDirectory(Path.Combine(directory.FullName, ".git"));
            var root = WriteProject(directory.FullName, "Root.csproj", """
                <PropertyGroup><TargetFrameworks>net10.0;net11.0</TargetFrameworks></PropertyGroup>
                <ItemGroup>
                  <ProjectReference Include="First/Shared.csproj" />
                </ItemGroup>
                <ItemGroup Condition="'$(TargetFramework)' == 'net11.0'">
                  <ProjectReference Include="Second/Shared.csproj" />
                </ItemGroup>
                """);
            var first = WriteProject(directory.FullName, "First/Shared.csproj", """
                <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                <ItemGroup><ProjectReference Include="../Second/Shared.csproj" /></ItemGroup>
                """);
            var second = WriteProject(directory.FullName, "Second/Shared.csproj", """
                <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                <ItemGroup><ProjectReference Include="../Cycle.csproj" /></ItemGroup>
                """);
            var cycle = WriteProject(directory.FullName, "Cycle.csproj", """
                <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                <ItemGroup><ProjectReference Include="Root.csproj" /></ItemGroup>
                """);
            var unrelated = WriteProject(directory.FullName, "Unrelated.csproj",
                "<PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>");

            var service = new GraphService(new MsBuildProjectAnalyzer());
            var graph = await service.BuildAsync(root);
            var fromLeaf = await service.BuildAsync(unrelated);
            var fromNested = await service.BuildAsync(first);
            Assert.Equal(graph.Nodes, fromLeaf.Nodes);
            Assert.Equal(graph.Edges, fromLeaf.Edges);
            Assert.Equal(graph.Nodes, fromNested.Nodes);
            Assert.Equal(graph.Edges, fromNested.Edges);
            Assert.Equal(new[] { root, first, second, cycle, unrelated }.Order(), graph.Nodes.Select(node => node.Id).Order());
            Assert.Equal(new[]
            {
                new ArchitectureEdge(root, first, DependencyType.Reference),
                new ArchitectureEdge(root, second, DependencyType.Reference),
                new ArchitectureEdge(first, second, DependencyType.Reference),
                new ArchitectureEdge(second, cycle, DependencyType.Reference),
                new ArchitectureEdge(cycle, root, DependencyType.Reference),
            }.OrderBy(edge => edge.SourceId).ThenBy(edge => edge.TargetId),
                graph.Edges.OrderBy(edge => edge.SourceId).ThenBy(edge => edge.TargetId));

            var layout = new VisualizationService(new LayeredGraphLayoutService()).CalculateLayout(graph);
            Assert.Equal(graph.Nodes.Count, layout.Values.Distinct().Count());

            var exported = JsonSerializer.Deserialize<ArchitectureGraph>(new JsonExporter().Export(graph));
            Assert.NotNull(exported);
            Assert.Equal(graph.Nodes, exported.Nodes);
            Assert.Equal(graph.Edges, exported.Edges);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static string WriteProject(string directory, string relativePath, string content)
    {
        var path = Path.GetFullPath(Path.Combine(directory, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"""<Project Sdk="Microsoft.NET.Sdk">{content}</Project>""");
        return path;
    }
}
