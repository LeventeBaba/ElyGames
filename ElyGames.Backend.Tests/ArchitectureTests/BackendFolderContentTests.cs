using ElyGames.Backend.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.ArchitectureTests;

[TestClass]
[TestCategory("Architecture")]
public sealed class BackendFolderContentTests
{
    [TestMethod]
    public void AbstractionsDeclaresOnlyInterfaces()
    {
        var violations = new List<string>();

        foreach (var file in FilesUnder("Abstractions"))
        {
            var declarations = file.FindTypeDeclarations().Where(type => type is not InterfaceDeclarationSyntax)
                .Concat(file.FindNodes<GlobalStatementSyntax>());
            foreach (var declaration in declarations)
            {
                violations.Add(file.Describe(declaration.SpanStart, "Abstractions must contain only interface declarations."));
            }
        }

        ArchitectureAssert.NoViolations(violations);
    }


    [TestMethod]
    [DataRow("Services")]
    [DataRow("Repositories")]
    [DataRow("Abstractions")]
    [DataRow("Requests")]
    [DataRow("Responses")]
    [DataRow("Models")]
    public void FoldersDoNotDeclareStaticMethods(string folder)
    {
        var violations = new List<string>();

        foreach (var file in FilesUnder(folder))
        {
            foreach (var method in file.FindNodes<MethodDeclarationSyntax>()
                .Where(method => method.Modifiers.Any(SyntaxKind.StaticKeyword)))
            {
                violations.Add(file.Describe(method.Identifier.SpanStart,
                    $"Static method '{method.Identifier.ValueText}' is prohibited under '{folder}'."));
            }
        }

        ArchitectureAssert.NoViolations(violations);
    }


    [TestMethod]
    [DataRow("Abstractions")]
    [DataRow("Requests")]
    [DataRow("Responses")]
    [DataRow("Models")]
    public void FoldersDoNotDeclareStaticClasses(string folder)
    {
        var violations = new List<string>();

        foreach (var file in FilesUnder(folder))
        {
            foreach (var type in file.FindNodes<ClassDeclarationSyntax>()
                .Where(type => type.Modifiers.Any(SyntaxKind.StaticKeyword)))
            {
                violations.Add(file.Describe(type.Identifier.SpanStart,
                    $"Static class '{type.Identifier.ValueText}' is prohibited under '{folder}'."));
            }
        }

        ArchitectureAssert.NoViolations(violations);
    }


    [TestMethod]
    public void ConstantsDeclaresOnlyStaticClassesWithReadOnlyValues()
    {
        var violations = new List<string>();

        foreach (var file in FilesUnder("Constants"))
        {
            foreach (var declaration in file.FindTypeDeclarations().Concat(file.FindNodes<GlobalStatementSyntax>()))
            {
                if (declaration is not ClassDeclarationSyntax type || !type.Modifiers.Any(SyntaxKind.StaticKeyword))
                {
                    violations.Add(file.Describe(declaration.SpanStart, "Constants must contain only static classes."));
                    continue;
                }

                foreach (var member in type.Members.Where(member => !IsAllowedConstantMember(member)))
                {
                    violations.Add(file.Describe(member.SpanStart,
                        $"'{type.Identifier.ValueText}' may declare only const fields, static readonly fields, and static getter-only properties."));
                }
            }
        }

        ArchitectureAssert.NoViolations(violations);
    }


    private static IEnumerable<CSharpSourceFile> FilesUnder(string folder)
    {
        return SolutionSourceLoader.Files.Where(file => file.IsBackendProject && file.IsInFolder(folder));
    }


    private static bool IsAllowedConstantMember(MemberDeclarationSyntax member)
    {
        return member switch
        {
            FieldDeclarationSyntax field => field.Modifiers.Any(SyntaxKind.ConstKeyword)
                || (field.Modifiers.Any(SyntaxKind.StaticKeyword) && field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)),
            PropertyDeclarationSyntax property => property.Modifiers.Any(SyntaxKind.StaticKeyword)
                && (property.ExpressionBody is not null
                    || property.AccessorList?.Accessors is { Count: 1 } accessors
                    && accessors[0].IsKind(SyntaxKind.GetAccessorDeclaration)),
            _ => false
        };
    }
}
