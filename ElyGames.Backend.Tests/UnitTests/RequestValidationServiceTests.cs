using ElyGames.Backend.Constants;
using ElyGames.Backend.Requests.Auth;
using ElyGames.Backend.Requests.EmailTemplates;
using ElyGames.Backend.Services.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.UnitTests;

[TestClass]
[TestCategory("Unit")]
public sealed class RequestValidationServiceTests
{
    private const string VerificationPayload = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private readonly RequestValidationService _validationService = new(new DataValidationService());


    [TestMethod]
    public void LogoutRequiresAnExplicitBoundedListAndAllowsDuplicates()
    {
        var id = Guid.NewGuid();
        Assert.IsFalse(_validationService.Validate((SessionsLogoutRequest?)null));
        Assert.IsFalse(_validationService.Validate(new SessionsLogoutRequest { SessionIds = null! }));
        Assert.IsTrue(_validationService.Validate(new SessionsLogoutRequest { SessionIds = [] }));
        Assert.IsTrue(_validationService.Validate(new SessionsLogoutRequest { SessionIds = [id, id] }));
        Assert.IsFalse(_validationService.Validate(new SessionsLogoutRequest { SessionIds = [Guid.Empty] }));
        Assert.IsTrue(_validationService.Validate(new SessionsLogoutRequest
        {
            SessionIds = Enumerable.Repeat(id, DataLengthConstants.SessionIdsMaxCount).ToArray()
        }));
        Assert.IsFalse(_validationService.Validate(new SessionsLogoutRequest
        {
            SessionIds = Enumerable.Repeat(id, DataLengthConstants.SessionIdsMaxCount + 1).ToArray()
        }));
    }


    [TestMethod]
    [DataRow(63, false)]
    [DataRow(64, true)]
    [DataRow(65, false)]
    public void BothRequestsRequireExactly64DecodedPasswordBytes(int length, bool expected)
    {
        Assert.AreEqual(expected, _validationService.Validate(new LoginRequest
        {
            EmailAddress = "person@example.com",
            PasswordSHA512 = new byte[length]
        }));

        Assert.AreEqual(expected, _validationService.Validate(new RegistrationRequest
        {
            EmailAddress = "person@example.com",
            Username = "Player42",
            PasswordSHA512 = new byte[length],
            Language = "HU"
        }));
    }


    [TestMethod]
    [DataRow("Hu", true)]
    [DataRow("en_us", true)]
    [DataRow("hu-HU", false)]
    [DataRow(" HU ", false)]
    [DataRow("1", false)]
    public void RegistrationAcceptsSupportedLanguageNamesIgnoringCase(string language, bool expected)
    {
        Assert.AreEqual(expected, _validationService.Validate(new RegistrationRequest
        {
            EmailAddress = "person@example.com",
            Username = "Player42",
            PasswordSHA512 = new byte[64],
            Language = language
        }));
    }


    [TestMethod]
    [DataRow(null, null, false)]
    [DataRow("", null, false)]
    [DataRow("ab", null, false)]
    [DataRow("A12", null, true)]
    [DataRow("Player42", "River7", true)]
    [DataRow("Player42", "", false)]
    [DataRow("Player42", "x", false)]
    [DataRow("Player42", "River?", false)]
    [DataRow("Player@42", null, false)]
    [DataRow("Player_42", null, false)]
    [DataRow("Player 42", null, false)]
    [DataRow("Player42 ", null, false)]
    [DataRow(" Player42", null, false)]
    [DataRow("Player42", "River ", false)]
    [DataRow("Pláyer42", null, false)]
    public void RegistrationValidatesRequiredAndOptionalUsernames(string? username, string? publicUsername, bool expected)
    {
        Assert.AreEqual(expected, _validationService.Validate(new RegistrationRequest
        {
            EmailAddress = "person@example.com",
            Username = username!,
            PublicUsername = publicUsername,
            PasswordSHA512 = new byte[64],
            Language = "HU"
        }));
    }


    [TestMethod]
    [DataRow(32, true)]
    [DataRow(33, false)]
    public void RegistrationEnforcesTheMaximumLengthForBothUsernames(int length, bool expected)
    {
        var name = new string('a', length);
        RegistrationRequest request = new()
        {
            EmailAddress = "person@example.com",
            Username = name,
            PublicUsername = "Public42",
            PasswordSHA512 = new byte[64],
            Language = "HU"
        };
        Assert.AreEqual(expected, _validationService.Validate(request));

        request = new RegistrationRequest
        {
            EmailAddress = request.EmailAddress,
            Username = "Player42",
            PublicUsername = name,
            PasswordSHA512 = request.PasswordSHA512,
            Language = request.Language
        };
        Assert.AreEqual(expected, _validationService.Validate(request));
    }


    [TestMethod]
    [DataRow(" person@example.com ", true)]
    [DataRow("Person <person@example.com>", false)]
    [DataRow("person\r\n@example.com", false)]
    [DataRow("person.example.com", false)]
    public void LoginRequiresABareEmailAddress(string emailAddress, bool expected)
    {
        Assert.AreEqual(expected, _validationService.Validate(new LoginRequest
        {
            EmailAddress = emailAddress,
            PasswordSHA512 = new byte[64]
        }));
    }


    [TestMethod]
    [DataRow(61, true)]
    [DataRow(62, false)]
    public void LoginEnforcesThe254CharacterEmailLimit(int finalLabelLength, bool expected)
    {
        var emailAddress = $"{new string('a', 64)}@{new string('b', 63)}.{new string('c', 63)}.{new string('d', finalLabelLength)}";

        Assert.AreEqual(expected, _validationService.Validate(new LoginRequest
        {
            EmailAddress = emailAddress,
            PasswordSHA512 = new byte[64]
        }));
    }


    [TestMethod]
    [DataRow("1-" + VerificationPayload, true)]
    [DataRow("1--" + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", true)]
    [DataRow("1-_" + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", true)]
    [DataRow("1-" + VerificationPayload + "=", false)]
    [DataRow(VerificationPayload, false)]
    [DataRow("32-" + VerificationPayload, false)]
    [DataRow("1-" + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB", false)]
    [DataRow("1-/" + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", false)]
    [DataRow("1- " + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", false)]
    public void EmailVerificationRequiresThePrefixedCanonicalUnpaddedCode(string code, bool expected)
    {
        Assert.AreEqual(expected, _validationService.Validate(new EmailVerificationRequest
        {
            VerificationCode = code
        }));
    }


    [TestMethod]
    [DataRow(0, 20, false)]
    [DataRow(1, 0, false)]
    [DataRow(1, 1, true)]
    [DataRow(1000, 100, true)]
    [DataRow(1001, 100, false)]
    [DataRow(1000, 101, false)]
    public void TemplateSearchValidatesEachPagingLimit(int pageNumber, int pageLength, bool expected)
    {
        var request = new EmailTemplateSearchRequest { PageNumber = pageNumber, PageLength = pageLength };

        Assert.AreEqual(expected, _validationService.Validate(request));
    }


    [TestMethod]
    [DataRow("   ", null, true)]
    [DataRow("Reg??tration", null, false)]
    [DataRow("Reg??tration", "suBject", true)]
    [DataRow("", "Substring", false)]
    [DataRow("reg", "0", false)]
    [DataRow("reg", "Name, Subject", false)]
    public void TemplateSearchRequiresKnownFieldsWhenAnExpressionIsGiven(
        string expression, string? field, bool expected)
    {
        var request = new EmailTemplateSearchRequest
        {
            PageNumber = 1,
            PageLength = 10,
            SearchExpression = expression,
            SearchFields = field is null ? [] : [field]
        };

        Assert.AreEqual(expected, _validationService.Validate(request));
    }


    [TestMethod]
    [DataRow("nameaScending", true)]
    [DataRow("Name", false)]
    [DataRow("0", false)]
    [DataRow("NameAscending, SubjectDescending", false)]
    public void TemplateSearchAcceptsOnlyNamedSortOptions(string option, bool expected)
    {
        var request = new EmailTemplateSearchRequest { PageNumber = 1, PageLength = 10, OrderedBy = option };

        Assert.AreEqual(expected, _validationService.Validate(request));
    }


    [TestMethod]
    [DataRow(256, true)]
    [DataRow(257, false)]
    public void TemplateSearchLimitsTheExpressionLength(int length, bool expected)
    {
        var request = new EmailTemplateSearchRequest
        {
            PageNumber = 1,
            PageLength = 10,
            SearchExpression = new string('a', length),
            SearchFields = ["Body"]
        };

        Assert.AreEqual(expected, _validationService.Validate(request));
    }
}
