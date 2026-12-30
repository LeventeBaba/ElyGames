namespace ElyGames.Backend.Internals.EmailTemplates;

public enum EmailTemplateType : byte
{
    RegistrationConfirmation = 1,
    RegistrationSuccess = 2,
    PasswordReset = 3,
    PasswordResetSuccessful = 4
}