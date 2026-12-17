using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ArchVision.Domain.Enums;
using ArchVision.Domain.Models;
using ArchVision.Infrastructure.Analyzers;
using Xunit;

namespace ArchVision.IntegrationTests;

public sealed class RoslynProjectAnalyzerTests
{
    [Theory]
    [InlineData("Demo.Api", "Demo.Contracts", "Demo.Api", "Demo.Contracts")]
    [InlineData("Demo", "Demo", "Api", "Contracts")]
    public async Task SingleProjectUsesNamespacesOrFoldersForLayerBoundaries(
        string apiNamespace, string contractsNamespace, string apiLayer, string contractsLayer)
    {
        var directory = Directory.CreateTempSubdirectory("ArchVision single ");
        try
        {
            var path = Path.Combine(directory.FullName, "Demo.csproj");
            File.WriteAllText(path, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """);
            var api = directory.CreateSubdirectory("Api");
            var contracts = directory.CreateSubdirectory("Contracts");
            File.WriteAllText(Path.Combine(contracts.FullName, "Contracts.cs"), $$"""
                namespace {{contractsNamespace}};
                public interface IService<T> {}
                public class Data {}
                """);
            File.WriteAllText(Path.Combine(api.FullName, "Api.cs"), $$"""
                using {{contractsNamespace}};
                namespace {{apiNamespace}};
                public class Service : IService<Data> {}
                public class Controller(Service service) {}
                """);

            var analyzer = new RoslynProjectAnalyzer();
            var projects = await new MsBuildProjectAnalyzer().AnalyzeAsync(directory.FullName);
            var cross = await analyzer.AnalyzeAcrossProjectsAsync(projects, default);
            var namespaces = await analyzer.AnalyzeNamespacesAsync(projects, default);
            if (apiNamespace == contractsNamespace)
            {
                Assert.Empty(namespaces.Nodes);
                Assert.Empty(namespaces.Edges);
            }
            else
            {
                Assert.Equal(2, namespaces.Nodes.Count);
                Assert.All(namespaces.Nodes, n => Assert.Equal(NodeType.Namespace, n.Type));
                var link = Assert.Single(namespaces.Edges);
                Assert.Equal(apiNamespace, link.SourceId);
                Assert.Equal(contractsNamespace, link.TargetId);
                Assert.Equal(2, link.Dependencies!.Count);
            }
            var nodes = cross.Nodes.ToDictionary(node => node.Id);
            Assert.Equal(3, nodes.Count);
            Assert.Equal(2, cross.Edges.Count);
            Assert.All(cross.Edges, edge =>
            {
                Assert.Equal(apiLayer, nodes[edge.SourceId].LayerName);
                Assert.Equal(contractsLayer, nodes[edge.TargetId].LayerName);
            });
            Assert.Contains(cross.Edges, edge => edge.Type == DependencyType.Implementation);
            Assert.DoesNotContain(cross.Nodes, node => node.Name.Contains("Controller"));
            var local = await analyzer.AnalyzeAsync(path);
            Assert.Contains(local.Nodes, node => node.Name.Contains("Controller"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ResolvesLocalBaseTypesAndInterfacesAcrossPartialDeclarations()
    {
        var directory = Directory.CreateTempSubdirectory("ArchVision types ");
        try
        {
            var project = Path.Combine(directory.FullName, "Example.csproj");
            File.WriteAllText(project, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <ItemGroup><Compile Remove="Excluded.cs" /></ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "Contracts.cs"), """
                namespace First { public class Base {} }
                namespace Second {
                    public class Base {}
                    public interface IRoot {}
                    public interface IChild<T> : IRoot {}
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "Example.cs"), """
                using Parent = Second.Base;
                namespace Second;
                public partial class Example : Parent {}
                public partial class Example : IChild<int> {}
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "Excluded.cs"), "class Hidden {}");

            var graph = await new RoslynProjectAnalyzer().AnalyzeAsync(project);
            Assert.Equal(4, graph.Nodes.Count);
            Assert.DoesNotContain(graph.Nodes, node => node.Id == "First.Base");
            Assert.Equal(3, graph.Edges.Count);
            Assert.Contains(new ArchitectureEdge("Second.Example", "Second.Base", DependencyType.Inheritance), graph.Edges);
            Assert.Contains(new ArchitectureEdge("Second.Example", "Second.IChild<T>", DependencyType.Implementation), graph.Edges);
            Assert.Contains(new ArchitectureEdge("Second.IChild<T>", "Second.IRoot", DependencyType.Inheritance), graph.Edges);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SeparatesLocalUsageFromCrossProjectReferences()
    {
        var directory = Directory.CreateTempSubdirectory("ArchVision layers ");
        try
        {
            var contracts = Directory.CreateDirectory(Path.Combine(directory.FullName, "Contracts"));
            var app = Directory.CreateDirectory(Path.Combine(directory.FullName, "App"));
            var appPath = Path.Combine(app.FullName, "App.csproj");
            File.WriteAllText(Path.Combine(contracts.FullName, "Contracts.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """);
            File.WriteAllText(appPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="../Contracts/Contracts.csproj" /></ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(contracts.FullName, "Types.cs"), """
                namespace Contracts;
                public interface IService {}
                public class Data {}
                public class Unused {}
                """);
            File.WriteAllText(Path.Combine(app.FullName, "Types.cs"), """
                using Contracts;
                public class Service : IService { public Data Load() => new Data(); }
                public class Client(Service service) {}
                public class Isolated { public Isolated Copy() => this; }
                """);

            var analyzer = new RoslynProjectAnalyzer();
            var local = await analyzer.AnalyzeAsync(appPath);
            Assert.Equal(2, local.Nodes.Count);
            Assert.Equal(new ArchitectureEdge("Client", "Service", DependencyType.Reference), Assert.Single(local.Edges));
            var projects = await new MsBuildProjectAnalyzer().AnalyzeAsync(directory.FullName);
            var cross = await analyzer.AnalyzeAcrossProjectsAsync(projects, default);
            Assert.Equal(3, cross.Nodes.Count);
            Assert.Equal(2, cross.Edges.Count);
            var namespaces = await analyzer.AnalyzeNamespacesAsync(projects, default);
            var link = Assert.Single(namespaces.Edges);
            Assert.Equal("(global)", link.SourceId);
            Assert.Equal("Contracts", link.TargetId);
            Assert.Equal(2, link.Dependencies!.Count);
            Assert.Contains(link.Dependencies, d => d.Type == DependencyType.Implementation);
            Assert.Contains(link.Dependencies, d => d.Type == DependencyType.Reference);
            var types = cross.Nodes.ToDictionary(node => node.Id);
            Assert.All(cross.Edges, edge =>
            {
                Assert.Equal("App", types[edge.SourceId].ProjectName);
                Assert.Equal("Contracts", types[edge.TargetId].ProjectName);
            });
            Assert.Contains(cross.Edges, edge => edge.Type == DependencyType.Implementation);
            Assert.Contains(cross.Edges, edge => edge.Type == DependencyType.Reference);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
