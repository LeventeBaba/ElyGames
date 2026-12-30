CREATE TABLE [dbo].[EmailTemplate]
(
    [Id] UNIQUEIDENTIFIER NOT NULL,
    [Name] NVARCHAR(200) NOT NULL,
    [Subject] NVARCHAR(255) NOT NULL,
    [Body] NVARCHAR(MAX) NOT NULL,
    [CreatedAt] DATETIMEOFFSET(7) NOT NULL,
    [LastModifiedAt] DATETIMEOFFSET(7) NOT NULL,
    [IsActive] BIT NOT NULL,
    [Type] TINYINT NOT NULL,
    [Language] TINYINT NOT NULL,

    CONSTRAINT [PK_EmailTemplate] PRIMARY KEY ([Id])
);

CREATE INDEX [IX_EmailTemplate_Type_Language] ON [dbo].[EmailTemplate] ([Type], [Language]);
