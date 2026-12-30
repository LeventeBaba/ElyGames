using System.Net;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Internals.VerificationCodes;
using ElyGames.Backend.Models;
using ElyGames.Backend.Services.Core;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.UnitTests;

[TestClass]
[TestCategory("Unit")]
public sealed class EmailBuilderServiceTests
{
    private const string CodeBody = "<a href=\"{{ActionUrl}}\">Continue</a><p>{{Code}}</p><p>{{ExpiresAt}}</p>";
    private readonly EmailBuilderService _emailBuilderService = new(new FrontendUrlService(Options.Create(new FrontendOptions
    {
        BaseUrl = "https://elygames.invalid",
        Routes = new() { ["EmailVerification"] = "/verify-email" }
    })));


    [TestMethod]
    public void BuildsConfirmationWithTheOriginalCodeLinkAndLocalizedUtcExpiry()
    {
        var template = CreateTemplate(EmailTemplateType.RegistrationConfirmation, CodeBody);
        var code = new IssuedVerificationCode
        {
            Code = "1-yx-_Ab",
            ExpiresAt = new DateTimeOffset(2026, 12, 30, 11, 42, 0, TimeSpan.FromHours(2))
        };

        var email = _emailBuilderService.Build(template, "person@example.com", code);

        Assert.AreEqual("person@example.com", email.RecipientAddress);
        StringAssert.Contains(email.HtmlBody, "https://elygames.invalid/verify-email#code=1-yx-_Ab");
        StringAssert.Contains(email.HtmlBody, "<p>1-yx-_Ab</p>");
        StringAssert.Contains(WebUtility.HtmlDecode(email.HtmlBody), "2026. 12. 30. 9:42 UTC");
    }


    [TestMethod]
    public void PasswordResetEmailEncodesLinkAttributesAndVisibleCode()
    {
        var template = CreateTemplate(EmailTemplateType.PasswordReset, CodeBody);
        var code = new IssuedVerificationCode { Code = "1-<unsafe>", ExpiresAt = DateTimeOffset.UnixEpoch };
        var url = new Uri("https://elygames.invalid/reset?a=1&b=2");

        var email = _emailBuilderService.Build(template, "person@example.com", code, url);

        StringAssert.Contains(email.HtmlBody, "reset?a=1&amp;b=2");
        StringAssert.Contains(email.HtmlBody, "1-&lt;unsafe&gt;");
    }


    [TestMethod]
    public void RejectsUnresolvedTemplatePlaceholders()
    {
        var template = CreateTemplate(EmailTemplateType.RegistrationSuccess, "<p>Welcome {{Unknown}}</p>");

        Assert.ThrowsExactly<InvalidOperationException>(() => _emailBuilderService.Build(template, "person@example.com"));
    }


    private static EmailTemplate CreateTemplate(EmailTemplateType type, string body)
    {
        return new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Name = "Test template",
            Subject = "Test subject",
            CreatedAt = DateTimeOffset.UnixEpoch,
            LastModifiedAt = DateTimeOffset.UnixEpoch,
            Type = type,
            Language = Language.HU,
            Body = body,
            IsActive = true
        };
    }
}
