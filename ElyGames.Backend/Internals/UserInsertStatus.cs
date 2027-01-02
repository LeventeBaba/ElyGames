namespace ElyGames.Backend.Internals;

public enum UserInsertStatus : byte
{
    Inserted,
    DuplicateEmail,
    DuplicateUsername
}
