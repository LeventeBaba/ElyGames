using System.Globalization;
using System.Text.Encodings.Web;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Internals.VerificationCodes;
using ElyGames.Backend.Models;
using static ElyGames.Backend.Constants.EmailTemplateConstants;

namespace ElyGames.Backend.Services.Core;

public sealed class EmailBuilderService : IEmailBuilderService
{
    private readonly IFrontendUrlService _frontendUrlService;


    public EmailBuilderService(IFrontendUrlService frontendUrlService)
    {
        _frontendUrlService = frontendUrlService;
    }




    public Email Build(
        EmailTemplate template, string recipientAddress, IssuedVerificationCode? code = null, Uri? actionUrl = null,
        DateTimeOffset? resetAt = null)
    {
        var body = template.Type switch
        {
            EmailTemplateType.RegistrationConfirmation or EmailTemplateType.PasswordReset => RenderCodeEmail(template, code, actionUrl),
            EmailTemplateType.RegistrationSuccess => template.Body,
            EmailTemplateType.PasswordResetSuccessful => RenderResetSuccessfulEmail(template, resetAt),
            _ => throw new InvalidOperationException($"Unsupported email template type {template.Type}.")
        };

        if (body.Contains("{{", StringComparison.Ordinal) || body.Contains("}}", StringComparison.Ordinal)
            || template.Subject.Contains("{{", StringComparison.Ordinal) || template.Subject.Contains("}}", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Unresolved email placeholders for {template.Type}/{template.Language}.");
        }

        return new Email
        {
            RecipientAddress = recipientAddress,
            Subject = template.Subject,
            HtmlBody = body,
            ExpiresAt = code?.ExpiresAt
        };
    }


    private string RenderCodeEmail(EmailTemplate template, IssuedVerificationCode? code, Uri? actionUrl)
    {
        if (code is null || !template.Body.Contains(CodePlaceholder, StringComparison.Ordinal)
            || !template.Body.Contains(ExpiryPlaceholder, StringComparison.Ordinal)
            || !template.Body.Contains(ActionPlaceholder, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Missing email code or required placeholders for {template.Type}/{template.Language}.");
        }

        if (template.Type == EmailTemplateType.RegistrationConfirmation)
        {
            actionUrl = _frontendUrlService.CreateEmailVerificationUrl(code.Code);
        }
        else
        {
            actionUrl ??= _frontendUrlService.CreatePasswordResetUrl(code.Code);
        }

        if (actionUrl is null || !actionUrl.IsAbsoluteUri || actionUrl.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException($"An HTTPS action URL is required for {template.Type}.");
        }

        var expiry = FormatUtc(code.ExpiresAt, template.Language, "g");
        var encoder = HtmlEncoder.Default;
        return template.Body.Replace(CodePlaceholder, encoder.Encode(code.Code), StringComparison.Ordinal)
            .Replace(ExpiryPlaceholder, encoder.Encode(expiry), StringComparison.Ordinal)
            .Replace(ActionPlaceholder, encoder.Encode(actionUrl.AbsoluteUri), StringComparison.Ordinal);
    }


    private string RenderResetSuccessfulEmail(EmailTemplate template, DateTimeOffset? resetAt)
    {
        if (resetAt is null || !template.Body.Contains(ResetAtPlaceholder, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Missing password-reset timestamp or placeholder for {template.Language}.");
        }

        var timestamp = HtmlEncoder.Default.Encode(FormatUtc(resetAt.Value, template.Language, "G"));
        return template.Body.Replace(ResetAtPlaceholder, timestamp, StringComparison.Ordinal);
    }


    private string FormatUtc(DateTimeOffset timestamp, Language language, string format)
    {
        var culture = CultureInfo.GetCultureInfo(language switch
        {
            Language.EN_US => "en-US",
            Language.HU => "hu-HU",
            _ => throw new InvalidOperationException($"Unsupported email language {language}.")
        });
        return timestamp.UtcDateTime.ToString(format, culture) + " UTC";
    }
}
