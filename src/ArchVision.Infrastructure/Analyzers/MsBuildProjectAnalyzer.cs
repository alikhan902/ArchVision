using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ArchVision.Application.Interfaces;
using ArchVision.Domain.Enums;
using ArchVision.Domain.Models;

namespace ArchVision.Infrastructure.Analyzers;

public sealed class MsBuildProjectAnalyzer : IProjectAnalyzer
{
    public async Task<ArchitectureGraph> AnalyzeAsync(
        string projectPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);
        var root = Path.GetFullPath(projectPath);
        var isDirectory = Directory.Exists(root);
        if (!isDirectory && !IsCSharpProject(root))
            throw new ArgumentException("Choose a .csproj file.", nameof(projectPath));

        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var projects = new Dictionary<string, ArchitectureNode>(comparer);
        var pending = new Queue<ArchitectureNode>();
        var edges = new List<ArchitectureEdge>();

        ArchitectureNode Visit(string path)
        {
            if (projects.TryGetValue(path, out var existing))
                return existing;

            var node = new ArchitectureNode(path, Path.GetFileNameWithoutExtension(path), NodeType.Project);
            projects.Add(path, node);
            pending.Enqueue(node);
            return node;
        }

        if (!isDirectory && !File.Exists(root))
            throw new FileNotFoundException($"Project file not found: {root}", root);

        var directory = isDirectory ? root : FindRepositoryDirectory(Path.GetDirectoryName(root)!);
        foreach (var project in DiscoverProjects(directory, cancellationToken).Order(comparer))
            Visit(project);
        if (!isDirectory)
            Visit(root);
        if (projects.Count == 0)
            throw new InvalidOperationException($"No C# projects found in {directory}.");
        while (pending.TryDequeue(out var source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(source.Id))
                throw new FileNotFoundException($"Project file not found: {source.Id}", source.Id);

            var references = await ReadReferencesAsync(source.Id, comparer, cancellationToken)
                .ConfigureAwait(false);
            foreach (var path in references.Order(comparer))
            {
                var target = Visit(path);
                edges.Add(new ArchitectureEdge(source.Id, target.Id, DependencyType.Reference));
            }
        }

        return new ArchitectureGraph(projects.Values.ToArray(), edges.ToArray());
    }

    private static string FindRepositoryDirectory(string directory)
    {
        string? solutionDirectory = null;
        for (var current = new DirectoryInfo(directory); current is not null; current = current.Parent)
        {
            if (Path.Exists(Path.Combine(current.FullName, ".git")))
                return current.FullName;

            if (solutionDirectory is null && current.EnumerateFiles("*.sln*")
                .Any(file => file.Extension is ".sln" or ".slnx"))
                solutionDirectory = current.FullName;
        }

        return solutionDirectory ?? directory;
    }

    private static IEnumerable<string> DiscoverProjects(string root, CancellationToken cancellationToken)
    {
        var directories = new Stack<string>();
        directories.Push(root);
        while (directories.TryPop(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var file in Directory.EnumerateFiles(directory))
                if (IsCSharpProject(file))
                    yield return file;

            foreach (var child in new DirectoryInfo(directory).EnumerateDirectories())
            {
                if (child.Name.StartsWith('.') || child.Name is "bin" or "obj" or "node_modules" ||
                    child.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    Path.Exists(Path.Combine(child.FullName, ".git")))
                    continue;
                directories.Push(child.FullName);
            }
        }
    }

    private static bool IsCSharpProject(string path) =>
        Path.GetExtension(path).Equals(".csproj", StringComparison.OrdinalIgnoreCase);

    private static async Task<HashSet<string>> ReadReferencesAsync(
        string projectPath, StringComparer comparer, CancellationToken cancellationToken)
    {
        using var outer = await EvaluateAsync(projectPath, null, cancellationToken).ConfigureAwait(false);
        var frameworks = outer.RootElement.GetProperty("Properties").GetProperty("TargetFrameworks")
            .GetString()?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        var references = new HashSet<string>(comparer);
        if (frameworks.Length == 0)
        {
            AddReferences(outer.RootElement, references);
            return references;
        }

        foreach (var framework in frameworks)
        {
            using var inner = await EvaluateAsync(projectPath, framework, cancellationToken).ConfigureAwait(false);
            AddReferences(inner.RootElement, references);
        }

        return references;
    }

    private static void AddReferences(JsonElement evaluation, HashSet<string> references)
    {
        foreach (var item in evaluation.GetProperty("Items").GetProperty("ProjectReference").EnumerateArray())
        {
            var path = item.GetProperty("FullPath").GetString();
            if (path is not null && IsCSharpProject(path))
                references.Add(Path.GetFullPath(path));
        }
    }

    private static async Task<JsonDocument> EvaluateAsync(
        string projectPath, string? framework, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(projectPath)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        startInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        foreach (var argument in new[]
        {
            "msbuild", projectPath, "-nologo", "-noAutoResponse", "-m:1",
            "-getProperty:TargetFrameworks", "-getItem:ProjectReference",
        })
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (framework is not null)
        {
            // Escaping keeps the value in one MSBuild property, even if it contains a separator.
            var escapedFramework = framework.Replace("%", "%25").Replace(",", "%2C").Replace(";", "%3B");
            startInfo.ArgumentList.Add($"-property:TargetFramework={escapedFramework}");
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception error)
        {
            throw new InvalidOperationException("Could not start dotnet. Check that the .NET SDK is on PATH.", error);
        }

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
            }

            await process.WaitForExitAsync().ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            throw;
        }

        var output = await stdout.ConfigureAwait(false);
        var diagnostic = await stderr.ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            var details = string.Join(Environment.NewLine, new[] { output.Trim(), diagnostic.Trim() }
                .Where(message => message.Length > 0));
            throw new InvalidOperationException($"MSBuild could not read {projectPath}.{Environment.NewLine}{details}");
        }

        try
        {
            return JsonDocument.Parse(output);
        }
        catch (JsonException error)
        {
            throw new InvalidOperationException($"MSBuild returned invalid data for {projectPath}.", error);
        }
    }
}
