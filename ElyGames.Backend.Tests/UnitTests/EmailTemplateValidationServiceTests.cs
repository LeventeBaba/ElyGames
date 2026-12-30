using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Models;
using ElyGames.Backend.Services.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.UnitTests;

[TestClass]
[TestCategory("Unit")]
public sealed class EmailTemplateValidationServiceTests
{
    private const string CodeBody = """
        <p><a href="{{ActionUrl}}">Continue</a></p><p>{{Code}} expires at {{ExpiresAt}}.</p>
        """;
    private readonly EmailTemplateValidationService _validator = new();


    [TestMethod]
    [DataRow(EmailTemplateType.RegistrationConfirmation, CodeBody)]
    [DataRow(EmailTemplateType.PasswordReset, CodeBody)]
    [DataRow(EmailTemplateType.RegistrationSuccess, "<p>Your account is ready.</p>")]
    [DataRow(EmailTemplateType.PasswordResetSuccessful, "<p>Reset at {{ResetAt}}.</p>")]
    public void AcceptsThePlaceholderContractForEachTemplateType(EmailTemplateType type, string body)
    {
        var result = _validator.Validate(CreateTemplate(type, body));

        Assert.IsFalse(result.HasInvalidHtml);
        Assert.IsFalse(result.HasInvalidPlaceholders);
        Assert.IsFalse(result.HasInvalidMetadata);
    }


    [TestMethod]
    public void DetectsHtmlErrorsEvenWhenTheRequiredPlaceholdersArePresent()
    {
        var body = """<p id="a" id="b">Reset at {{ResetAt}}.</p>""";

        var result = _validator.Validate(CreateTemplate(EmailTemplateType.PasswordResetSuccessful, body));

        Assert.IsTrue(result.HasInvalidHtml);
        Assert.IsFalse(result.HasInvalidPlaceholders);
    }


    [TestMethod]
    [DataRow("<p>Reset at {{ResetDate}}.</p>")]
    [DataRow("<p>Reset at {{resetat}}.</p>")]
    [DataRow("<p>Reset at {{ResetAt}} or {{OtherDate}}.</p>")]
    [DataRow("<p>Reset at {{ResetAt}} or {{OtherDate.</p>")]
    [DataRow("<p>Reset successful.</p><!-- {{ResetAt}} -->")]
    [DataRow("<p>Reset at &#123;&#123;ResetAt&#125;&#125;.</p><!-- {{ResetAt}} -->")]
    public void RejectsWrongOrNonRenderableTimestampTokensInValidHtml(string body)
    {
        var result = _validator.Validate(CreateTemplate(EmailTemplateType.PasswordResetSuccessful, body));

        Assert.IsFalse(result.HasInvalidHtml);
        Assert.IsTrue(result.HasInvalidPlaceholders);
    }


    [TestMethod]
    [DataRow("""<p><span data-href="{{ActionUrl}}">Continue</span></p>""")]
    [DataRow("""<p><a href="https://example.com/?next={{ActionUrl}}">Continue</a></p>""")]
    [DataRow("""<p><a href={{ActionUrl}}>Continue</a></p>""")]
    public void RequiresTheActionUrlToBeTheWholeQuotedHrefOfAnAnchor(string link)
    {
        var result = _validator.Validate(CreateTemplate(EmailTemplateType.PasswordReset,
            link + "<p>{{Code}} expires at {{ExpiresAt}}.</p>"));

        Assert.IsFalse(result.HasInvalidHtml);
        Assert.IsTrue(result.HasInvalidPlaceholders);
    }


    [TestMethod]
    public void DetectsAPlaceholderInAnOtherwiseValidSubject()
    {
        var template = CreateTemplate(EmailTemplateType.RegistrationSuccess, "<p>Your account is ready.</p>");
        template.Subject = "Welcome {{Name}}";

        var result = _validator.Validate(template);

        Assert.IsFalse(result.HasInvalidHtml);
        Assert.IsTrue(result.HasInvalidPlaceholders);
        Assert.IsFalse(result.HasInvalidMetadata);
    }


    private static EmailTemplate CreateTemplate(EmailTemplateType type, string body)
    {
        return new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Name = "Mail template",
            Subject = "Subject",
            CreatedAt = DateTimeOffset.UnixEpoch,
            LastModifiedAt = DateTimeOffset.UnixEpoch,
            Type = type,
            Language = Language.EN_US,
            Body = body,
            IsActive = true
        };
    }
}
