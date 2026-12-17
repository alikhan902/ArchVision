using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ArchVision.Application.Interfaces;
using ArchVision.Domain.Enums;
using ArchVision.Domain.Models;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ArchVision.Infrastructure.Analyzers;

public sealed class RoslynProjectAnalyzer : ITypeAnalyzer
{
    private static readonly MetadataReference CoreLibrary = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);

    public Task<ArchitectureGraph> AnalyzeAsync(string projectPath, CancellationToken cancellationToken = default) =>
        AnalyzeProjectsAsync([Path.GetFullPath(projectPath)], Scope.Local, cancellationToken);

    public Task<ArchitectureGraph> AnalyzeAcrossProjectsAsync(ArchitectureGraph projects, CancellationToken cancellationToken) =>
        AnalyzeProjectsAsync(projects.Nodes.Select(node => node.Id), Scope.CrossLayer, cancellationToken);

    public Task<ArchitectureGraph> AnalyzeNamespacesAsync(ArchitectureGraph projects, CancellationToken cancellationToken) =>
        AnalyzeProjectsAsync(projects.Nodes.Select(node => node.Id), Scope.Namespaces, cancellationToken);

    private enum Scope { Local, CrossLayer, Namespaces }

    private sealed record ProjectSources(string Framework, SyntaxTree[] Trees, string[] References);

    private static async Task<ArchitectureGraph> AnalyzeProjectsAsync(IEnumerable<string> paths, Scope scope, CancellationToken token)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var projects = new Dictionary<string, List<ProjectSources>>(comparer);
        var names = new Dictionary<string, string>(comparer);
        var projectPaths = paths.ToArray();
        var singleProjectLayers = scope == Scope.CrossLayer && projectPaths.Length == 1;
        var acrossAssemblies = scope == Scope.CrossLayer && !singleProjectLayers;
        var sources = new List<ProjectSources>[projectPaths.Length];
        var parallel = new ParallelOptions
        {
            CancellationToken = token,
            MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount),
        };
        await Parallel.ForEachAsync(Enumerable.Range(0, projectPaths.Length), parallel, async (index, ct) =>
        {
            sources[index] = await ReadSourcesAsync(projectPaths[index], ct);
        });
        for (var index = 0; index < projectPaths.Length; index++)
        {
            projects[projectPaths[index]] = sources[index];
            names[projectPaths[index]] = $"Project{index}";
        }

        var owners = names.ToDictionary(pair => pair.Value, pair => pair.Key);
        var compilations = new Dictionary<ProjectSources, CSharpCompilation>();
        var nodes = new Dictionary<string, ArchitectureNode>(StringComparer.Ordinal);
        var edges = new HashSet<ArchitectureEdge>();
        foreach (var (path, variants) in projects)
        {
            foreach (var variant in variants)
            {
                token.ThrowIfCancellationRequested();
                var compilation = Compile(path, variant, new HashSet<string>(comparer));
                if (acrossAssemblies && !compilation.References.OfType<CompilationReference>().Any())
                    continue;

                var candidates = CandidateNames(compilation, acrossAssemblies, scope == Scope.Namespaces, token);
                var layers = singleProjectLayers ? FindLayers(compilation, path, token) : null;
                Parallel.ForEach(compilation.SyntaxTrees, parallel, tree =>
                {
                    var localNodes = new Dictionary<string, ArchitectureNode>(StringComparer.Ordinal);
                    var localEdges = new HashSet<ArchitectureEdge>();
                    AddRelationships(compilation.GetSemanticModel(tree), owners, acrossAssemblies, scope == Scope.Namespaces, layers, candidates,
                        localNodes, localEdges, token);
                    lock (nodes)
                    {
                        foreach (var pair in localNodes)
                            nodes.TryAdd(pair.Key, pair.Value);
                        edges.UnionWith(localEdges);
                    }
                });
            }
        }

        if (scope == Scope.Namespaces)
            return GroupNamespaces(nodes, edges);

        return new ArchitectureGraph(nodes.Values
            .OrderBy(node => node.Id, StringComparer.Ordinal).ToArray(),
            edges.OrderBy(edge => edge.SourceId, StringComparer.Ordinal)
                .ThenBy(edge => edge.TargetId, StringComparer.Ordinal).ThenBy(edge => edge.Type).ToArray());

        CSharpCompilation Compile(string path, ProjectSources variant, HashSet<string> stack)
        {
            if (compilations.TryGetValue(variant, out var cached))
                return cached;

            stack.Add(path);
            var references = new Dictionary<string, MetadataReference> { ["runtime"] = CoreLibrary };
            foreach (var dependency in variant.References)
            {
                if (stack.Contains(dependency) || !projects.TryGetValue(dependency, out var candidates))
                    continue;

                var match = candidates.FirstOrDefault(item => item.Framework == variant.Framework) ?? candidates[0];
                var child = Compile(dependency, match, stack);
                references[child.AssemblyName!] = child.ToMetadataReference();
                foreach (var indirect in child.References.OfType<CompilationReference>())
                    references.TryAdd(indirect.Compilation.AssemblyName!, indirect);
            }
            stack.Remove(path);
            return compilations[variant] = CSharpCompilation.Create(names[path], variant.Trees, references.Values,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        }
    }

    private static ArchitectureGraph GroupNamespaces(Dictionary<string, ArchitectureNode> types, HashSet<ArchitectureEdge> edges)
    {
        var links = edges.GroupBy(e => (Source: types[e.SourceId].LayerName!, Target: types[e.TargetId].LayerName!))
            .OrderBy(g => g.Key.Source, StringComparer.Ordinal).ThenBy(g => g.Key.Target, StringComparer.Ordinal)
            .Select(g => new ArchitectureEdge(g.Key.Source, g.Key.Target, DependencyType.Reference)
            {
                Dependencies = g.OrderBy(e => e.SourceId, StringComparer.Ordinal).ThenBy(e => e.TargetId, StringComparer.Ordinal)
                    .ThenBy(e => e.Type)
                    .Select(e => new TypeDependency(types[e.SourceId].Name, types[e.TargetId].Name, e.Type)).ToArray()
            }).ToArray();
        var names = links.SelectMany(e => new[] { e.SourceId, e.TargetId }).Distinct().Order(StringComparer.Ordinal);
        var nodes = names.Select(name => new ArchitectureNode(name, name, NodeType.Namespace)).ToArray();
        return new ArchitectureGraph(nodes, links);
    }

    private static async Task<List<ProjectSources>> ReadSourcesAsync(string path, CancellationToken token)
    {
        using var outer = await MsBuildProjectAnalyzer.EvaluateAsync(path, null, token, includeSources: true);
        var frameworks = outer.RootElement.GetProperty("Properties").GetProperty("TargetFrameworks")
            .GetString()!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (frameworks.Length == 0)
            return [await ParseAsync(outer.RootElement, token)];

        var variants = new List<ProjectSources>();
        foreach (var framework in frameworks)
        {
            using var inner = await MsBuildProjectAnalyzer.EvaluateAsync(path, framework, token, includeSources: true);
            variants.Add(await ParseAsync(inner.RootElement, token));
        }
        return variants;
    }

    private static async Task<ProjectSources> ParseAsync(JsonElement evaluation, CancellationToken token)
    {
        var properties = evaluation.GetProperty("Properties");
        var items = evaluation.GetProperty("Items");
        var constants = properties.GetProperty("DefineConstants").GetString()!
            .Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries);
        var options = new CSharpParseOptions(preprocessorSymbols: constants);
        var trees = new List<SyntaxTree>();
        foreach (var item in items.GetProperty("Compile").EnumerateArray())
        {
            var file = item.GetProperty("FullPath").GetString()!;
            var text = await File.ReadAllTextAsync(file, token);
            trees.Add(CSharpSyntaxTree.ParseText(text, options, file, cancellationToken: token));
        }
        var imports = items.GetProperty("Using").EnumerateArray()
            .Select(item => $"global using {item.GetProperty("Identity").GetString()};");
        trees.Add(CSharpSyntaxTree.ParseText(string.Join(Environment.NewLine, imports), options, cancellationToken: token));
        var references = items.GetProperty("ProjectReference").EnumerateArray()
            .Where(item => !item.TryGetProperty("ReferenceOutputAssembly", out var value) ||
                !string.Equals(value.GetString(), "false", StringComparison.OrdinalIgnoreCase))
            .Select(item => item.GetProperty("FullPath").GetString()!).ToArray();
        return new ProjectSources(properties.GetProperty("TargetFramework").GetString()!, trees.ToArray(), references);
    }

    // Binding a single identifier can force Roslyn to bind a whole method body.
    // Avoid that work for names which cannot denote a type or member in the target assemblies.
    private static HashSet<string> CandidateNames(CSharpCompilation compilation, bool across, bool namespaces, CancellationToken token)
    {
        var names = new HashSet<string>(StringComparer.Ordinal) { "var" };
        if (across || namespaces)
        {
            foreach (var reference in compilation.References.OfType<CompilationReference>())
                Collect(reference.Compilation.Assembly.GlobalNamespace);
        }
        if (!across)
            Collect(compilation.Assembly.GlobalNamespace);

        foreach (var tree in compilation.SyntaxTrees)
        {
            foreach (var directive in tree.GetRoot(token).DescendantNodes(n => n is not TypeDeclarationSyntax)
                         .OfType<UsingDirectiveSyntax>())
                if (directive.Alias is { } alias)
                    names.Add(alias.Name.Identifier.ValueText);
        }
        return names;

        void Collect(INamespaceOrTypeSymbol container)
        {
            token.ThrowIfCancellationRequested();
            foreach (var member in container.GetMembers())
            {
                if (member is INamespaceOrTypeSymbol nested)
                    Collect(nested);
                names.Add(member.Name);
                if (member.Name.EndsWith("Attribute", StringComparison.Ordinal))
                    names.Add(member.Name[..^9]);
            }
        }
    }

    private static Dictionary<INamedTypeSymbol, string> FindLayers(
        CSharpCompilation compilation, string projectPath, CancellationToken token)
    {
        var layers = new Dictionary<INamedTypeSymbol, string>(SymbolEqualityComparer.Default);
        var directory = Path.GetDirectoryName(projectPath)!;
        var namespaces = new HashSet<string>(StringComparer.Ordinal);
        Collect(compilation.Assembly.GlobalNamespace);
        if (namespaces.Count > 1)
            return layers;

        // A flat namespace can still contain distinct layers in top-level project folders.
        foreach (var type in layers.Keys.ToArray())
        {
            token.ThrowIfCancellationRequested();
            var file = type.DeclaringSyntaxReferences[0].SyntaxTree.FilePath;
            var relative = Path.GetRelativePath(directory, file);
            var separator = relative.IndexOf(Path.DirectorySeparatorChar);
            layers[type] = separator < 0 ? "(root)" : relative[..separator];
        }
        return layers;

        void Collect(INamespaceOrTypeSymbol container)
        {
            token.ThrowIfCancellationRequested();
            foreach (var member in container.GetMembers())
            {
                if (member is INamespaceSymbol child)
                    Collect(child);
                else if (member is INamedTypeSymbol type && type.DeclaringSyntaxReferences.Length > 0 &&
                         type.TypeKind is TypeKind.Class or TypeKind.Interface or TypeKind.Struct)
                {
                    var name = type.ContainingNamespace.IsGlobalNamespace
                        ? "(global)" : type.ContainingNamespace.ToDisplayString();
                    namespaces.Add(name);
                    layers.Add(type, name);
                    Collect(type);
                }
            }
        }
    }

    private static void AddRelationships(SemanticModel model, Dictionary<string, string> owners, bool across, bool namespaces,
        Dictionary<INamedTypeSymbol, string>? layers, HashSet<string> candidates,
        Dictionary<string, ArchitectureNode> nodes, HashSet<ArchitectureEdge> edges,
        CancellationToken token)
    {
        var tree = model.SyntaxTree;
        var bySymbol = new Dictionary<INamedTypeSymbol, ArchitectureNode>(SymbolEqualityComparer.Default);
        foreach (var declaration in tree.GetRoot(token).DescendantNodes().OfType<TypeDeclarationSyntax>())
        {
            if (model.GetDeclaredSymbol(declaration, token) is not INamedTypeSymbol symbol)
                continue;

            ArchitectureNode? source = null;
            Add(symbol.BaseType, DependencyType.Inheritance);
            foreach (var contract in symbol.Interfaces)
                Add(contract, symbol.TypeKind == TypeKind.Interface ? DependencyType.Inheritance : DependencyType.Implementation);

            // A nested declaration owns its own dependencies.
            foreach (var name in declaration.DescendantNodes(node => node is not TypeDeclarationSyntax || node == declaration)
                .OfType<SimpleNameSyntax>())
            {
                if (name.Parent is BaseTypeSyntax || !candidates.Contains(name.Identifier.ValueText))
                    continue;
                var bound = model.GetSymbolInfo(name, token).Symbol;
                var target = bound switch
                {
                    INamedTypeSymbol type => type,
                    IMethodSymbol method => (method.ReducedFrom ?? method).ContainingType,
                    IFieldSymbol or IPropertySymbol or IEventSymbol => bound.ContainingType,
                    _ => null,
                };
                Add(target, DependencyType.Reference);
            }

            void Add(INamedTypeSymbol? target, DependencyType kind)
            {
                if (target is null || target.IsAnonymousType || target.IsImplicitlyDeclared || target.TypeKind is not (TypeKind.Class or TypeKind.Interface or TypeKind.Struct)
                    || !owners.ContainsKey(target.ContainingAssembly.Name))
                    return;
                var sameAssembly = SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, target.ContainingAssembly);
                if ((!namespaces && across == sameAssembly) || SymbolEqualityComparer.Default.Equals(symbol, target.OriginalDefinition))
                    return;
                if (layers is not null && (!layers.TryGetValue(symbol, out var sourceLayer) ||
                    !layers.TryGetValue(target.OriginalDefinition, out var targetLayer) || sourceLayer == targetLayer))
                    return;
                if (kind == DependencyType.Reference &&
                    (SymbolEqualityComparer.Default.Equals(symbol.BaseType?.OriginalDefinition, target.OriginalDefinition) ||
                     symbol.Interfaces.Any(i => SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, target.OriginalDefinition))))
                    return;

                source ??= Node(symbol);
                var destination = Node(target.OriginalDefinition);
                if (namespaces && source.LayerName == destination.LayerName)
                    return;
                edges.Add(new ArchitectureEdge(source.Id, destination.Id, kind));
            }
        }

        ArchitectureNode Node(INamedTypeSymbol type)
        {
            if (bySymbol.TryGetValue(type, out var cached))
                return cached;
            var path = owners[type.ContainingAssembly.Name];
            var name = type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
            if (type.IsFileLocal)
                name += $" ({type.Locations[0].SourceTree?.FilePath})";
            var id = across || namespaces ? $"{path} :: {name}" : name;
            if (nodes.TryGetValue(id, out var node))
                return node;
            if (namespaces)
                return bySymbol[type] = nodes[id] = new ArchitectureNode(id,
                    $"{Path.GetFileNameWithoutExtension(path)} · {name}", NodeType.Type)
                {
                    LayerName = type.ContainingNamespace.IsGlobalNamespace
                        ? "(global)" : type.ContainingNamespace.ToDisplayString()
                };
            var kind = type.IsRecord ? "record" : type.TypeKind.ToString().ToLowerInvariant();
            return bySymbol[type] = nodes[id] = new ArchitectureNode(id,
                $"{kind} {type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}", NodeType.Type)
            {
                ProjectName = across ? Path.GetFileNameWithoutExtension(path) : null,
                LayerName = layers?[type],
            };
        }
    }
}
