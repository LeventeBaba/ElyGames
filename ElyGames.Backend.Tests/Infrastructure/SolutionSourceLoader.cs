using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace ElyGames.Backend.Tests.Infrastructure;

internal static class SolutionSourceLoader
{
    private const string SolutionFileName = "ElyGames.slnx";
    private const string BackendProjectPath = "ElyGames.Backend/ElyGames.Backend.csproj";

    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", "bin", "obj"
    };

    private static readonly CSharpParseOptions DebugParseOptions =
        new(LanguageVersion.Latest, preprocessorSymbols: ["DEBUG", "TRACE"]);
    private static readonly CSharpParseOptions ReleaseParseOptions =
        new(LanguageVersion.Latest, preprocessorSymbols: ["TRACE"]);

    private static readonly Lazy<IReadOnlyList<CSharpSourceFile>> SourceFiles = new(Load);


    internal static IReadOnlyList<CSharpSourceFile> Files => SourceFiles.Value;


    private static IReadOnlyList<CSharpSourceFile> Load()
    {
        var solutionPath = FindSolutionPath();
        var solutionDirectory = Path.GetDirectoryName(solutionPath)!;
        var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var projects = XDocument.Load(solutionPath)
            .Descendants("Project")
            .Select(project => (string?)project.Attribute("Path"))
            .OfType<string>()
            .Where(path => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(path => Path.GetFullPath(path.Replace('\\', '/'), solutionDirectory))
            .Distinct(pathComparer)
            .ToArray();

        if (projects.Length == 0)
        {
            throw new InvalidOperationException($"No C# projects were found in {solutionPath}.");
        }

        var projectDirectories = projects.Select(path => Path.GetDirectoryName(path)!).ToHashSet(pathComparer);
        var backendPath = Path.GetFullPath(BackendProjectPath, solutionDirectory);
        var files = new List<CSharpSourceFile>();

        foreach (var project in projects)
        {
            if (!File.Exists(project))
            {
                throw new FileNotFoundException("A C# project listed in the solution could not be found.", project);
            }

            var projectDirectory = Path.GetDirectoryName(project)!;
            foreach (var path in EnumerateSources(projectDirectory, projectDirectories))
            {
                var text = SourceText.From(File.ReadAllText(path));
                var debugRoot = CSharpSyntaxTree.ParseText(text, DebugParseOptions, path).GetCompilationUnitRoot();
                var releaseRoot = CSharpSyntaxTree.ParseText(text, ReleaseParseOptions, path).GetCompilationUnitRoot();
                files.Add(new CSharpSourceFile(
                    GetRelativePath(solutionDirectory, path),
                    GetRelativePath(projectDirectory, path),
                    pathComparer.Equals(project, backendPath),
                    text,
                    [debugRoot, releaseRoot]));
            }
        }

        if (files.Count == 0)
        {
            throw new InvalidOperationException($"No C# source files were found for {solutionPath}.");
        }

        return files;
    }


    private static string FindSolutionPath()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                var path = Path.Combine(directory.FullName, SolutionFileName);
                if (File.Exists(path))
                {
                    return path;
                }
            }
        }

        throw new FileNotFoundException(
            $"Could not locate {SolutionFileName}. Run architecture tests from the solution checkout.", SolutionFileName);
    }


    private static IEnumerable<string> EnumerateSources(string directory, HashSet<string> projectDirectories)
    {
        foreach (var path in Directory.EnumerateFiles(directory, "*.cs"))
        {
            yield return path;
        }

        foreach (var child in new DirectoryInfo(directory).EnumerateDirectories())
        {
            if (ExcludedDirectories.Contains(child.Name) || projectDirectories.Contains(child.FullName)
                || child.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                continue;
            }

            foreach (var path in EnumerateSources(child.FullName, projectDirectories))
            {
                yield return path;
            }
        }
    }


    private static string GetRelativePath(string directory, string path)
    {
        return Path.GetRelativePath(directory, path).Replace('\\', '/');
    }
}
