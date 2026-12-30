using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Models;
using ElyGames.Backend.Services.Core;

namespace ElyGames.Backend.Tests.Fakes;

internal sealed class InvalidDefaultEmailTemplateValidationService : IEmailTemplateValidationService
{
    private readonly EmailTemplateValidationService _validator = new();


    public EmailTemplateValidationResult Validate(EmailTemplate template)
    {
        if (template.Type == EmailTemplateType.PasswordResetSuccessful && template.Language == Language.HU)
        {
            template.Body = """<p id="first" id="second">Reset at {{ResetDate}}.</p>""";
        }

        return _validator.Validate(template);
    }


    public EmailTemplateBodyValidationResult ValidateBody(EmailTemplateType type, string body)
    {
        return _validator.ValidateBody(type, body);
    }


    public bool IsValidName(string name)
    {
        return _validator.IsValidName(name);
    }


    public bool IsValidSubject(string subject)
    {
        return _validator.IsValidSubject(subject);
    }
}
