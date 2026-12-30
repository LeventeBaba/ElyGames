using ElyGames.Backend.Internals.EmailDelivery;

namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IEmailTransportService
{
    Task SendAsync(Email email, CancellationToken cancellationToken);
}
