namespace ElyGames.Backend.Internals;

public enum UserRole : byte
{
    UnverifiedUser = 0,
    VerifiedUser = 1,
    BannedUser = 2,
    Admin = 3,
    SuperAdmin = 4
}