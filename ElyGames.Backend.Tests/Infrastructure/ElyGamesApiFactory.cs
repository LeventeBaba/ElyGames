using System.Security.Cryptography;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Controllers;
using ElyGames.Backend.Constants;
using System.Globalization;
using ElyGames.Backend.Services.HostedServices;
using ElyGames.Backend.Tests.Fakes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;

namespace ElyGames.Backend.Tests.Infrastructure;

internal sealed class ElyGamesApiFactory : WebApplicationFactory<AuthController>
{
    public const string TokenIssuer = "ElyGames.IntegrationTests";
    public const string TokenAudience = "ElyGames.IntegrationTests.Client";

    private readonly string _connectionString;
    private readonly bool _failTemplateSeeding;
    private readonly bool _enableEmailRetryWorker;
    private readonly TimeProvider? _clock;
    private readonly string _keyRingPath;
    private readonly string _logDirectory;
    private readonly bool _ownsLogDirectory;
    private readonly int _deviceLimit;
    private readonly int _refreshTokenLimit;

    public SymmetricSecurityKey SigningKey { get; }

    public DeviceProofSigner ProofSigner { get; }

    public RecordingEmailService EmailSender { get; } = new();


    public ElyGamesApiFactory(string connectionString, bool failTemplateSeeding = false,
        bool enableEmailRetryWorker = false, TimeProvider? clock = null, string? keyRingPath = null,
        string? logDirectory = null, SymmetricSecurityKey? signingKey = null,
        int deviceLimit = DeviceSessionConstants.DefaultDeviceLimit,
        int refreshTokenLimit = DeviceSessionConstants.DefaultRefreshTokenLimit)
    {
        _connectionString = connectionString;
        SigningKey = signingKey ?? new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        _failTemplateSeeding = failTemplateSeeding;
        _enableEmailRetryWorker = enableEmailRetryWorker;
        _clock = clock;
        ProofSigner = new DeviceProofSigner(clock ?? TimeProvider.System);
        _keyRingPath = keyRingPath ?? Path.Combine(Path.GetTempPath(), "ElyGamesIntegration", $"keyring-{Environment.ProcessId}");
        _ownsLogDirectory = logDirectory is null;
        _deviceLimit = deviceLimit;
        _refreshTokenLimit = refreshTokenLimit;
        _logDirectory = logDirectory ?? Path.Combine(Path.GetTempPath(), "ElyGamesIntegration", "Logs", Guid.NewGuid().ToString("N"));
    }




    public HttpClient CreateApiClient(bool prepareProof = true)
    {
        return prepareProof ? CreateDefaultClient(new Uri("https://localhost"), new DeviceProofHandler(ProofSigner))
            : CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = false
            });
    }


    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
        {
            // Exercise the cleanup pass explicitly so it cannot race with expired-code test data.
            var workers = services.Where(service => service.ServiceType == typeof(IHostedService)
                && (service.ImplementationType == typeof(VerificationCodeCleanUpHostedService)
                    || service.ImplementationType == typeof(UnverifiedUserCleanUpHostedService)
                    || service.ImplementationType == typeof(DeviceSessionCleanUpHostedService)
                    || service.ImplementationType == typeof(UserSecurityActionCleanUpHostedService)
                    || (!_enableEmailRetryWorker && service.ImplementationType == typeof(EmailRetryHostedService)))).ToArray();
            foreach (var worker in workers)
            {
                services.Remove(worker);
            }

            if (_failTemplateSeeding)
            {
                services.RemoveAll<IEmailTemplateService>();
                services.AddScoped<IEmailTemplateService, FakeEmailTemplateService>();
            }

            services.RemoveAll<IEmailTransportService>();
            services.AddSingleton<IEmailTransportService>(EmailSender);
            if (_clock is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(_clock);
            }
        });
    }


    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        // Program reads these values before Build, so pass them as early host settings.
        builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:ElyGames"] = _connectionString,
                ["Jwt:Issuer"] = TokenIssuer,
                ["Jwt:Audience"] = TokenAudience,
                ["Jwt:Key"] = Convert.ToBase64String(SigningKey.Key),
                ["Jwt:AccessTokenLifetimeMinutes"] = "5",
                ["DeviceSessions:PublicApiBaseUrl"] = "https://localhost",
                ["DeviceSessions:DeviceLimit"] = _deviceLimit.ToString(CultureInfo.InvariantCulture),
                ["DeviceSessions:RefreshTokenLimit"] = _refreshTokenLimit.ToString(CultureInfo.InvariantCulture),
                ["EmailRetry:KeyRingPath"] = _keyRingPath,
                ["Logging:File:Directory"] = _logDirectory
            }));

        return base.CreateHost(builder);
    }


    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        ProofSigner.Dispose();
        if (_ownsLogDirectory && Directory.Exists(_logDirectory))
        {
            Directory.Delete(_logDirectory, recursive: true);
        }
    }
}
