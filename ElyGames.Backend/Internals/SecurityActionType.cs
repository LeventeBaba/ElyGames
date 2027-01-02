namespace ElyGames.Backend.Internals;

public enum SecurityActionType : byte
{
    Registration = 1,
    EmailVerification = 2,
    Login = 3,
    PasswordReset = 4,
    DeviceRemoval = 5
}
