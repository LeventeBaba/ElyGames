using ElyGames.Backend.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.ArchitectureTests;

[TestClass]
[TestCategory("Architecture")]
public sealed class MemberSpacingTests
{
    [TestMethod]
    public void AdjacentMethodsHaveTwoBlankLines()
    {
        CheckSpacing((previous, next) => previous is MethodDeclarationSyntax && next is MethodDeclarationSyntax, 2);
    }


    [TestMethod]
    public void AdjacentConstructorsAndMethodsHaveFourBlankLines()
    {
        CheckSpacing((previous, next) =>
            previous is ConstructorDeclarationSyntax && next is MethodDeclarationSyntax
            || previous is MethodDeclarationSyntax && next is ConstructorDeclarationSyntax, 4);
    }


    private static void CheckSpacing(
        Func<MemberDeclarationSyntax, MemberDeclarationSyntax, bool> matches, int requiredBlankLines)
    {
        var violations = new List<string>();

        foreach (var file in SolutionSourceLoader.Files)
        {
            foreach (var type in file.FindNodes<TypeDeclarationSyntax>())
            {
                if (type is InterfaceDeclarationSyntax)
                {
                    continue;
                }

                foreach (var (previous, next) in type.Members.Zip(type.Members.Skip(1)))
                {
                    if (!matches(previous, next))
                    {
                        continue;
                    }

                    var count = CountBlankLines(file, previous, next);
                    if (count < requiredBlankLines)
                    {
                        violations.Add(file.Describe(next.GetFirstToken().SpanStart,
                            $"Expected at least {requiredBlankLines} blank lines between declarations in '{type.Identifier.ValueText}'. Found {count}."));
                    }
                }
            }
        }

        ArchitectureAssert.NoViolations(violations);
    }


    private static int CountBlankLines(CSharpSourceFile file, MemberDeclarationSyntax previous, MemberDeclarationSyntax next)
    {
        var nextStart = next.SpanStart;
        foreach (var trivia in next.GetLeadingTrivia())
        {
            if (trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
            {
                nextStart = Math.Min(nextStart, trivia.SpanStart);
            }
        }

        var firstLine = file.Text.Lines.GetLineFromPosition(previous.Span.End - 1).LineNumber + 1;
        var nextLine = file.Text.Lines.GetLineFromPosition(nextStart).LineNumber;
        var blankLines = 0;

        for (var index = firstLine; index < nextLine; index++)
        {
            if (string.IsNullOrWhiteSpace(file.Text.Lines[index].ToString()))
            {
                blankLines++;
            }
        }

        return blankLines;
    }
}
