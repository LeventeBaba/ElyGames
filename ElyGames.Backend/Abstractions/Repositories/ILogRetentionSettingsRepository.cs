using ElyGames.Backend.Models;

namespace ElyGames.Backend.Abstractions.Repositories;

public interface ILogRetentionSettingsRepository
{
    Task<LogRetentionSettings?> GetAsync(CancellationToken cancellationToken);
    Task UpdateAsync(LogRetentionSettings settings, CancellationToken cancellationToken);
}
