using System.Security.Cryptography;
using ElyGames.Backend.Abstractions.Persistence;
using ElyGames.Backend.Abstractions.Repositories;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.DeviceSessions;
using Microsoft.Extensions.DependencyInjection;

namespace ElyGames.Backend.Tests.Infrastructure;

internal static class SessionTestTokens
{
    public static async Task<string> IssueAsync(IServiceProvider services, Guid userId, UserRole role, byte[]? thumbprint = null)
    {
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var unit = provider.GetRequiredService<IUnitOfWork>();
        var repository = provider.GetRequiredService<IDeviceSessionRepository>();
        var sessions = provider.GetRequiredService<IDeviceSessionService>();
        var now = provider.GetRequiredService<TimeProvider>().GetUtcNow();
        return await unit.ExecuteInTransactionAsync(async token =>
        {
            if (!await repository.LockAccountAsync(userId, token))
            {
                throw new InvalidOperationException("The fixture must insert the account before opening a session.");
            }

            var proof = new DeviceProof(thumbprint ?? RandomNumberGenerator.GetBytes(32),
                RandomNumberGenerator.GetBytes(32), now.AddMinutes(1));
            var issued = await sessions.OpenAsync(new SessionAccount(userId, 0, role), proof, token);
            return issued.Response.AccessToken;
        }, CancellationToken.None);
    }
}
