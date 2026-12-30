using System.Threading.Channels;
using System.Threading.RateLimiting;
using ElyGames.Backend.Constants;

namespace ElyGames.Backend.Internals.Auth;

public sealed class PasswordResetRequestQueue : IDisposable
{
    private readonly Channel<string> _requests;
    private readonly TimeProvider _clock;
    private readonly ILogger<PasswordResetRequestQueue> _logger;
    private readonly Lock _warningLock = new();
    private long? _lastWarningTimestamp;

    private readonly PartitionedRateLimiter<string> _rateLimiter = PartitionedRateLimiter.Create<string, string>(address =>
        RateLimitPartition.GetFixedWindowLimiter(address, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = SecurityConstants.PasswordResetRequestsPerClient,
            Window = SecurityConstants.PasswordResetRequestWindow,
            QueueLimit = 0
        }));


    public PasswordResetRequestQueue(TimeProvider clock, ILogger<PasswordResetRequestQueue> logger)
    {
        _clock = clock;
        _logger = logger;
        _requests = Channel.CreateBounded<string>(
            new BoundedChannelOptions(SecurityConstants.PasswordResetRequestQueueCapacity)
            {
                SingleReader = true,
                FullMode = BoundedChannelFullMode.DropWrite
            }, _ => LogQueueFull());
    }




    public void Enqueue(string emailAddress, string clientAddress)
    {
        using var lease = _rateLimiter.AttemptAcquire(clientAddress);
        if (lease.IsAcquired)
        {
            _requests.Writer.TryWrite(emailAddress);
        }
    }


    public IAsyncEnumerable<string> ReadAllAsync(CancellationToken cancellationToken)
    {
        return _requests.Reader.ReadAllAsync(cancellationToken);
    }


    public void Dispose()
    {
        _requests.Writer.TryComplete();
        _rateLimiter.Dispose();
    }


    private void LogQueueFull()
    {
        lock (_warningLock)
        {
            var now = _clock.GetTimestamp();
            if (_lastWarningTimestamp is { } last && _clock.GetElapsedTime(last, now) < SecurityConstants.PasswordResetQueueWarningInterval)
            {
                return;
            }

            _lastWarningTimestamp = now;
        }

        _logger.LogWarning(LoggingConstants.PasswordResetQueueFullEventId,
            "The password-reset request queue is full. A request was dropped.");
    }
}
