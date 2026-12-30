using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.Infrastructure;

internal static class ArchitectureAssert
{
    internal static void NoViolations(IEnumerable<string> violations)
    {
        var messages = violations.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        if (messages.Length > 0)
        {
            Assert.Fail($"Found {messages.Length} architecture violation(s).{Environment.NewLine}{string.Join(Environment.NewLine, messages)}");
        }
    }
}
