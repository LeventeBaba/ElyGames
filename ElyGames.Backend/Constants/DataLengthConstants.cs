namespace ElyGames.Backend.Constants;

public static class DataLengthConstants
{
    public const int SessionIdsMaxCount = 100;
    public const int EmailAddressMaxLength = 254;
    public const int UsernameMinLength = 3;
    public const int UsernameMaxLength = 32;
    public const int PasswordSha512LengthBytes = 64;
    public const int VerificationCodeLengthBytes = 32;
    public const int VerificationCodeEncodedLength = 43;
    public const int EmailTemplateSearchPageNumberMin = 1;
    public const int EmailTemplateSearchPageNumberMax = 1_000;
    public const int EmailTemplateSearchPageLengthMin = 1;
    public const int EmailTemplateSearchPageLengthMax = 100;
    public const int EmailTemplateSearchExpressionMaxLength = 256;
    public const int EmailTemplateNameMaxLength = 200;
    public const int EmailTemplateSubjectMaxLength = 255;
    public const int LogRetentionMinSeconds = 24 * 60 * 60 + 1;
    public const int LogRetentionMaxSeconds = 365 * 24 * 60 * 60;
}
