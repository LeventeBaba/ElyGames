using ElyGames.Backend.Internals;
using ElyGames.Backend.Services.Core;
using ElyGames.Backend.Tests.Fakes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.UnitTests;

[TestClass]
[TestCategory("Unit")]
public sealed class UserServiceTests
{
    [TestMethod]
    public async Task RegistrationAndLookupPassTheSameNormalizedEmailToTheRepository()
    {
        var repository = new RecordingUserRepository();
        var userService = new UserService(repository);

        await userService.TryRegisterUnverifiedUserAsync(
            " Person@Example.COM ", "Player42", "River42", Language.HU, [], [], CancellationToken.None);
        await userService.FindByEmailAsync(" PERSON@EXAMPLE.Com ", CancellationToken.None);

        Assert.AreEqual("person@example.com", repository.InsertedUser?.Email);
        Assert.AreEqual("Player42", repository.InsertedUser?.Username);
        Assert.AreEqual("River42", repository.InsertedUser?.PublicUsername);
        Assert.AreEqual("person@example.com", repository.LookedUpEmail);
    }
}
