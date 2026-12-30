using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace ElyGames.Backend.Tests.Infrastructure;

internal sealed record CSharpSourceFile(
    string SolutionRelativePath,
    string ProjectRelativePath,
    bool IsBackendProject,
    SourceText Text,
    IReadOnlyList<CompilationUnitSyntax> SyntaxRoots)
{
    internal string FileName => Path.GetFileNameWithoutExtension(ProjectRelativePath);


    internal bool IsInFolder(string folder)
    {
        return ProjectRelativePath.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase);
    }


    internal IEnumerable<TNode> FindNodes<TNode>() where TNode : SyntaxNode
    {
        return SyntaxRoots.SelectMany(root => root.DescendantNodes().OfType<TNode>());
    }


    internal IEnumerable<MemberDeclarationSyntax> FindTypeDeclarations()
    {
        return FindNodes<MemberDeclarationSyntax>()
            .Where(node => node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax);
    }


    internal string Describe(int position, string message)
    {
        var line = Text.Lines.GetLineFromPosition(position).LineNumber + 1;
        return $"{SolutionRelativePath}:{line}: {message}";
    }
}
