using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals;
using System.Buffers;
using System.Buffers.Text;
using System.Net.Mail;

namespace ElyGames.Backend.Services.Core;

public sealed class DataValidationService : IDataValidationService
{
    public bool IsValidEmailAddress(string? emailAddress)
    {
        if (string.IsNullOrWhiteSpace(emailAddress))
        {
            return false;
        }

        var trimmedEmailAddress = emailAddress.Trim();

        return trimmedEmailAddress.Length <= DataLengthConstants.EmailAddressMaxLength
            && !trimmedEmailAddress.Any(char.IsControl)
            && MailAddress.TryCreate(trimmedEmailAddress, out var address)
            && string.Equals(trimmedEmailAddress, address.Address, StringComparison.Ordinal);
    }


    public bool IsValidUsername(string? username)
    {
        return username is { Length: >= DataLengthConstants.UsernameMinLength and <= DataLengthConstants.UsernameMaxLength }
            && username.All(char.IsAsciiLetterOrDigit);
    }


    public bool IsValidPasswordSha512(byte[]? passwordSha512)
    {
        return passwordSha512?.Length == DataLengthConstants.PasswordSha512LengthBytes;
    }


    public bool IsValidLanguage(string? language)
    {
        return string.Equals(language, nameof(Language.EN_US), StringComparison.OrdinalIgnoreCase)
            || string.Equals(language, nameof(Language.HU), StringComparison.OrdinalIgnoreCase);
    }


    public bool IsValidLogRetentionPeriod(TimeSpan retentionPeriod)
    {
        var ticks = retentionPeriod.Ticks;
        return ticks >= DataLengthConstants.LogRetentionMinSeconds * TimeSpan.TicksPerSecond
            && ticks <= DataLengthConstants.LogRetentionMaxSeconds * TimeSpan.TicksPerSecond
            && ticks % TimeSpan.TicksPerSecond == 0;
    }


    public bool IsValidEnumOptionName<TEnum>(string? value) where TEnum : struct, Enum
    {
        return Enum.GetNames<TEnum>().Contains(value, StringComparer.OrdinalIgnoreCase);
    }


    public bool TryDecodeVerificationCode(string? code, Span<byte> decodedCode)
    {
        var prefix = VerificationCodeConstants.CodePrefix;
        if (code is null || code.Length != prefix.Length + DataLengthConstants.VerificationCodeEncodedLength
            || !code.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var payload = code.AsSpan(prefix.Length);
        var status = Base64Url.DecodeFromChars(payload, decodedCode, out _, out var bytesWritten);
        return status == OperationStatus.Done
            && bytesWritten == DataLengthConstants.VerificationCodeLengthBytes
            && payload.SequenceEqual(Base64Url.EncodeToString(decodedCode[..bytesWritten]).AsSpan());
    }
}
