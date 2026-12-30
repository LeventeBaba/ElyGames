using ElyGames.Backend.Internals;
using ElyGames.Backend.Services.Core;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.UnitTests;

[TestClass]
[TestCategory("Unit")]
public sealed class FrontendUrlServiceTests
{
    [TestMethod]
    public void VerificationLinkUsesTheConfiguredOriginAndKeepsTheWholeCodeInTheFragment()
    {
        var service = new FrontendUrlService(Options.Create(new FrontendOptions
        {
            BaseUrl = "https://elygames.invalid/app/",
            Routes = new() { ["EmailVerification"] = "/verify-email" }
        }));

        var url = service.CreateEmailVerificationUrl("1-yx-_Ab");

        Assert.AreEqual("https://elygames.invalid/app/verify-email#code=1-yx-_Ab", url.AbsoluteUri);
        Assert.IsEmpty(url.Query);
    }


    [TestMethod]
    [DataRow("http://elygames.invalid", "/verify-email")]
    [DataRow("https://user@elygames.invalid", "/verify-email")]
    [DataRow("https://elygames.invalid", "//other.invalid/verify-email")]
    [DataRow("https://elygames.invalid", "/\\other.invalid")]
    [DataRow("https://elygames.invalid", "/verify-email?next=/")]
    public void RejectsInvalidFrontendAddresses(string baseUrl, string route)
    {
        var service = new FrontendUrlService(Options.Create(new FrontendOptions
        {
            BaseUrl = baseUrl,
            Routes = new() { ["EmailVerification"] = route }
        }));

        Assert.ThrowsExactly<InvalidOperationException>(() => service.CreateEmailVerificationUrl("1-example"));
    }
}
