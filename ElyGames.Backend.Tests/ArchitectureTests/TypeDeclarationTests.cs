using ElyGames.Backend.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.ArchitectureTests;

[TestClass]
[TestCategory("Architecture")]
public sealed class TypeDeclarationTests
{
    [TestMethod]
    public void SourceFilesDeclareAtMostOneType()
    {
        var violations = new List<string>();

        foreach (var file in SolutionSourceLoader.Files)
        {
            var declarations = file.FindTypeDeclarations()
                .Select(GetIdentifier)
                .DistinctBy(identifier => identifier.SpanStart)
                .ToArray();

            if (declarations.Length > 1)
            {
                var names = string.Join(", ", declarations.Select(identifier => identifier.ValueText));
                violations.Add(file.Describe(declarations[1].SpanStart,
                    $"Expected at most one type declaration. Found {names}."));
            }
        }

        ArchitectureAssert.NoViolations(violations);
    }


    [TestMethod]
    public void TypeNamesMatchTheirFileNames()
    {
        var violations = new List<string>();

        foreach (var file in SolutionSourceLoader.Files)
        {
            foreach (var declaration in file.FindTypeDeclarations())
            {
                var identifier = GetIdentifier(declaration);

                if (identifier.ValueText != file.FileName)
                {
                    violations.Add(file.Describe(identifier.SpanStart,
                        $"Type '{identifier.ValueText}' should be in '{identifier.ValueText}.cs'."));
                }
            }
        }

        ArchitectureAssert.NoViolations(violations);
    }


    [TestMethod]
    public void InterfaceNamesStartWithI()
    {
        var violations = new List<string>();

        foreach (var file in SolutionSourceLoader.Files)
        {
            foreach (var declaration in file.FindNodes<InterfaceDeclarationSyntax>())
            {
                var identifier = declaration.Identifier;

                if (!identifier.ValueText.StartsWith("I", StringComparison.Ordinal))
                {
                    violations.Add(file.Describe(identifier.SpanStart,
                        $"Interface name '{identifier.ValueText}' must start with 'I'."));
                }
            }
        }

        ArchitectureAssert.NoViolations(violations);
    }


    private static SyntaxToken GetIdentifier(MemberDeclarationSyntax declaration)
    {
        return declaration switch
        {
            BaseTypeDeclarationSyntax type => type.Identifier,
            DelegateDeclarationSyntax delegateType => delegateType.Identifier,
            _ => throw new ArgumentOutOfRangeException(nameof(declaration))
        };
    }
}
