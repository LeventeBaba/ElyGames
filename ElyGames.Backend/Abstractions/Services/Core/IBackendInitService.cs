namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IBackendInitService
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
}
