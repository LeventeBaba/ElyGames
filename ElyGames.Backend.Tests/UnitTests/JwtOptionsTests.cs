using ElyGames.Backend.Internals.Auth;
using Microsoft.Extensions.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.UnitTests;

[TestClass]
[TestCategory("Unit")]
public sealed class JwtOptionsTests
{
    [TestMethod]
    [DataRow("Jwt:Issuer", null, "Issuer and Jwt:Audience")]
    [DataRow("Jwt:Audience", null, "Issuer and Jwt:Audience")]
    [DataRow("Jwt:Key", "%%%malformed%%%", "Base64")]
    [DataRow("Jwt:Key", "AQIDBA==", "at least 32 bytes")]
    [DataRow("Jwt:AccessTokenLifetimeMinutes", "0", "greater than zero")]
    public void RejectsInvalidStartupSettings(string setting, string? value, string errorDetail)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Jwt:Issuer"] = "unit-tests",
            ["Jwt:Audience"] = "unit-tests",
            ["Jwt:Key"] = Convert.ToBase64String(new byte[32]),
            ["Jwt:AccessTokenLifetimeMinutes"] = "5"
        };
        settings[setting] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var exception = Assert.ThrowsExactly<InvalidOperationException>(() => JwtOptions.Load(configuration));

        StringAssert.Contains(exception.Message, errorDetail);
    }
}
