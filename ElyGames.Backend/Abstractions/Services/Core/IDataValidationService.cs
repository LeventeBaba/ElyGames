namespace ElyGames.Backend.Abstractions.Services.Core;

public interface IDataValidationService
{
    bool IsValidEmailAddress(string? emailAddress);

    bool IsValidUsername(string? username);

    bool IsValidPasswordSha512(byte[]? passwordSha512);

    bool IsValidLanguage(string? language);

    bool IsValidLogRetentionPeriod(TimeSpan retentionPeriod);

    bool IsValidEnumOptionName<TEnum>(string? value) where TEnum : struct, Enum;

    bool TryDecodeVerificationCode(string? code, Span<byte> decodedCode);
}
