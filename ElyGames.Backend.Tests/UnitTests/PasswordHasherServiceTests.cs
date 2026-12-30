using ElyGames.Backend.Services.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.UnitTests;

[TestClass]
[TestCategory("Unit")]
public sealed class PasswordHasherServiceTests
{
    private readonly PasswordHasherService _passwordHasherService = new();
    private readonly byte[] _digest = Enumerable.Range(0, 64).Select(value => (byte)value).ToArray();
    private readonly byte[] _salt = Enumerable.Range(0, 32).Select(value => (byte)value).ToArray();

    // Format byte 01 followed by an independently computed PBKDF2-HMAC-SHA256 vector at 600,000 iterations.
    private readonly byte[] _versionOneHash = Convert.FromHexString(
        "01C53974DA95DFE31123A18607C2A4E1F9E341AB353CC8ADE77E7BA0689BF9EEC0");


    [TestMethod]
    public void VerifiesAnExistingVersionOneHash()
    {
        Assert.IsTrue(_passwordHasherService.VerifyPassword(_digest, _versionOneHash, _salt, CancellationToken.None));
    }


    [TestMethod]
    public void RejectsAnUnknownVersionEvenWhenTheHashBytesMatch()
    {
        var unknownVersionHash = (byte[])_versionOneHash.Clone();
        unknownVersionHash[0] = 0xff;

        Assert.IsFalse(_passwordHasherService.VerifyPassword(_digest, unknownVersionHash, _salt, CancellationToken.None));
    }


    [TestMethod]
    public void HashingTheSameDigestTwiceUsesFreshSalts()
    {
        var first = _passwordHasherService.HashPassword(_digest, CancellationToken.None);
        var second = _passwordHasherService.HashPassword(_digest, CancellationToken.None);

        Assert.HasCount(32, first.Salt);
        Assert.HasCount(32, second.Salt);
        Assert.IsFalse(first.Salt.AsSpan().SequenceEqual(second.Salt));
        Assert.IsFalse(first.Hash.AsSpan().SequenceEqual(second.Hash));
    }
}
