namespace ElyGames.Backend.Internals.EmailTemplates;

public enum EmailTemplateOrderByOptions : byte
{
    LastModifiedAtDescending,
    LastModifiedAtAscending,
    CreatedAtDescending,
    CreatedAtAscending,
    NameAscending,
    NameDescending,
    SubjectAscending,
    SubjectDescending
}
