using ElyGames.Backend.Internals.DeviceSessions;
using ElyGames.Backend.Services.Core;
using ElyGames.Backend.Tests.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.UnitTests;

[TestClass]
[TestCategory("Unit")]
public sealed class DeviceProofServiceTests
{
    [TestMethod]
    public void ProofMustMatchTheEndpointAndBeFreshAndSigned()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var signer = new DeviceProofSigner(clock);
        var root = new Uri("https://localhost/");
        var target = new Uri(root, "ElyGames/Auth/Refresh");
        var path = new PathString(target.AbsolutePath);
        var options = new DeviceSessionOptions
        {
            PublicApiBaseUrl = root, BrowserOrigin = "https://localhost", IdleLifetime = TimeSpan.FromDays(7),
            AbsoluteLifetime = TimeSpan.FromDays(30), InactiveDeviceRetention = TimeSpan.FromDays(90),
            DeviceLimit = 10, RefreshTokenLimit = 4096
        };
        var service = new DeviceProofService(options, clock, new EphemeralDataProtectionProvider());
        var nonce = service.Validate(null, HttpMethods.Post, path).Nonce;
        Assert.IsNotNull(nonce);

        var valid = signer.Sign(target, nonce);
        var result = service.Validate(valid, HttpMethods.Post, path);
        Assert.IsNotNull(result.Proof);
        CollectionAssert.AreEqual(signer.Thumbprint, result.Proof.KeyThumbprint);
        Assert.IsNull(service.Validate(signer.Sign(target, nonce, method: "GET"), HttpMethods.Post, path).Proof);
        Assert.IsNull(service.Validate(signer.Sign(new Uri(root, "/different"), nonce), HttpMethods.Post, path).Proof);
        Assert.IsNull(service.Validate(signer.Sign(target, nonce, issuedAt: clock.GetUtcNow().AddMinutes(-5)), HttpMethods.Post, path).Proof);
        var tampered = valid[..^1] + (valid[^1] == 'A' ? "B" : "A");
        Assert.IsNull(service.Validate(tampered, HttpMethods.Post, path).Proof);
        Assert.IsNotNull(service.Validate(signer.Sign(target, nonce + "changed"), HttpMethods.Post, path).Nonce);

        var deleteNonce = service.Validate(null, HttpMethods.Delete, path).Nonce;
        Assert.IsNotNull(deleteNonce);
        Assert.IsNull(service.Validate(valid, HttpMethods.Delete, path).Proof);
        var wrongNonce = signer.Sign(target, nonce, method: HttpMethods.Delete);
        Assert.IsNotNull(service.Validate(wrongNonce, HttpMethods.Delete, path).Nonce);
        var deleteProof = signer.Sign(target, deleteNonce, method: HttpMethods.Delete);
        Assert.IsNotNull(service.Validate(deleteProof, HttpMethods.Delete, path).Proof);
    }
}
