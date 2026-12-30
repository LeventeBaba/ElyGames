using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.Infrastructure;

[TestClass]
public sealed class IntegrationTestCleanup
{
    [AssemblyCleanup]
    public static Task DisposeSqlServerAsync()
    {
        return SqlServerTestFixture.DisposeAsync();
    }
}
