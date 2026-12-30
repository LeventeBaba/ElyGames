using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals.Auth;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLog;
using NLog.Config;
using NLog.Extensions.Logging;
using NLog.Targets;

namespace ElyGames.Backend.Tests.UnitTests;

[TestClass]
[TestCategory("Unit")]
public sealed class PasswordResetRequestQueueTests
{
    [TestMethod]
    public void FullQueueWarnsAtMostOncePerIntervalAndRateLimitedRequestsStayQuiet()
    {
        var target = new MemoryTarget { Layout = "${level} ${message}" };
        var configuration = new LoggingConfiguration();
        configuration.AddRuleForAllLevels(target);
        using var logFactory = new LogFactory { Configuration = configuration };
        using var provider = new NLogLoggerProvider(new NLogProviderOptions(), logFactory);
        using var loggerFactory = new LoggerFactory([provider]);
        var clock = new FakeTimeProvider();
        using var queue = new PasswordResetRequestQueue(clock, loggerFactory.CreateLogger<PasswordResetRequestQueue>());
        const string address = "private@example.com";
        const string client = "192.0.2.1";

        for (var index = 0; index < SecurityConstants.PasswordResetRequestQueueCapacity; index++)
        {
            queue.Enqueue(address, $"client-{index}");
        }

        Assert.IsEmpty(target.Logs);
        for (var index = 0; index <= SecurityConstants.PasswordResetRequestsPerClient; index++)
        {
            queue.Enqueue(address, client);
        }

        Assert.HasCount(1, target.Logs);
        StringAssert.StartsWith(target.Logs[0], "Warn ");
        Assert.IsFalse(target.Logs[0].Contains(address, StringComparison.Ordinal));
        Assert.IsFalse(target.Logs[0].Contains(client, StringComparison.Ordinal));

        clock.Advance(SecurityConstants.PasswordResetQueueWarningInterval);
        queue.Enqueue(address, client);
        Assert.HasCount(1, target.Logs);
        queue.Enqueue(address, "other-client");
        Assert.HasCount(2, target.Logs);
    }
}
