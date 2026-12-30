namespace ElyGames.Backend.Internals.EmailTemplates;

public enum EmailTemplateMutationStatus : byte
{
    Succeeded,
    NotFound,
    Conflict,
    InvalidChanges
}
