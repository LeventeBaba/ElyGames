using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Internals.VerificationCodes;
using ElyGames.Backend.Models;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IEmailBuilderService
{
    Email Build(EmailTemplate template, string recipientAddress, IssuedVerificationCode? code = null, Uri? actionUrl = null,
        DateTimeOffset? resetAt = null);
}
