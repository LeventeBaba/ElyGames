using ElyGames.Backend.Tests.Infrastructure;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.ArchitectureTests;

[TestClass]
[TestCategory("Architecture")]
public sealed class BackendFolderNamingTests
{
    [TestMethod]
    [DataRow("Services", "Service")]
    [DataRow("Repositories", "Repository")]
    [DataRow("Requests", "Request")]
    [DataRow("Responses", "Response")]
    [DataRow("Abstractions/Services", "Service")]
    [DataRow("Abstractions/Repositories", "Repository")]
    public void SourceFilesUseTheRequiredSuffix(string folder, string suffix)
    {
        var violations = SolutionSourceLoader.Files
            .Where(file => file.IsBackendProject && file.IsInFolder(folder))
            .Where(file => !file.FileName.EndsWith(suffix, StringComparison.Ordinal))
            .Select(file => file.Describe(0, $"C# files under '{folder}' must end in '{suffix}.cs'."));

        ArchitectureAssert.NoViolations(violations);
    }
}
