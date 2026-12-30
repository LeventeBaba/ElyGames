using ElyGames.Backend.Exceptions;
using ElyGames.Backend.Internals.EmailDelivery;
using ElyGames.Backend.Services.Core;
using ElyGames.Backend.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.UnitTests;

[TestClass]
[TestCategory("Unit")]
public sealed class EmailDeliveryServiceTests
{
    private readonly Email _email = new()
    {
        RecipientAddress = "person@example.com",
        Subject = "Account notification",
        HtmlBody = "<p>A rendered email</p>"
    };

    private readonly ManualEmailRetryClock _clock = new();


    [TestMethod]
    public async Task SuccessfulDeliveryDoesNotCreateARetry()
    {
        var sender = new RecordingEmailService();
        var queue = new RecordingEmailRetryQueueService();
        var delivery = new EmailDeliveryService(sender, queue, _clock, NullLogger<EmailDeliveryService>.Instance);

        await delivery.SendAsync(_email, CancellationToken.None);

        Assert.HasCount(1, sender.GetAttempts(_email.RecipientAddress));
        Assert.IsEmpty(queue.Pending);
    }


    [TestMethod]
    [DataRow(EmailDeliveryFailureKind.Temporary)]
    [DataRow(EmailDeliveryFailureKind.TransportUnavailable)]
    public async Task TransientFailureEnqueuesTheSameRenderedEmail(EmailDeliveryFailureKind kind)
    {
        var sender = new RecordingEmailService { FailingRecipient = _email.RecipientAddress, FailureKind = kind };
        var queue = new RecordingEmailRetryQueueService();
        var delivery = new EmailDeliveryService(sender, queue, _clock, NullLogger<EmailDeliveryService>.Instance);
        var userId = Guid.NewGuid();

        await delivery.SendAsync(_email, CancellationToken.None, userId);

        var pending = queue.Pending.Single();
        Assert.AreSame(_email, pending.Email);
        Assert.AreEqual(userId, pending.UserId);
        Assert.HasCount(1, sender.GetAttempts(_email.RecipientAddress));
    }


    [TestMethod]
    public async Task PermanentRejectionIsReportedWithoutCreatingARetry()
    {
        var sender = new RecordingEmailService { FailingRecipient = _email.RecipientAddress };
        var queue = new RecordingEmailRetryQueueService();
        var delivery = new EmailDeliveryService(sender, queue, _clock, NullLogger<EmailDeliveryService>.Instance);

        await Assert.ThrowsExactlyAsync<EmailDeliveryException>(() => delivery.SendAsync(_email, CancellationToken.None));

        Assert.HasCount(1, sender.GetAttempts(_email.RecipientAddress));
        Assert.IsEmpty(queue.Pending);
    }
}
