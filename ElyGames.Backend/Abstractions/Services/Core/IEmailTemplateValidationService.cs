using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Models;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IEmailTemplateValidationService
{
    EmailTemplateValidationResult Validate(EmailTemplate template);
    EmailTemplateBodyValidationResult ValidateBody(EmailTemplateType type, string body);
    bool IsValidName(string name);
    bool IsValidSubject(string subject);
}
