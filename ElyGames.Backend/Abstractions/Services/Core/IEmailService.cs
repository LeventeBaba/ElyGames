using ElyGames.Backend.Internals.EmailDelivery;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IEmailService
{
    Task SendAsync(Email email, CancellationToken cancellationToken, Guid? userId = null);
}
