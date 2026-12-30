CREATE TABLE [dbo].[User]
(
    [Id] UNIQUEIDENTIFIER NOT NULL,
    [Email] NVARCHAR(254) NOT NULL,
    [PasswordHash] VARBINARY(MAX) NOT NULL,
    [PasswordSalt] VARBINARY(MAX) NOT NULL,
    [Role] TINYINT NOT NULL,
    [RegisteredAt] DATETIMEOFFSET(7) NOT NULL,
    [LastSuccessfulLoginAt] DATETIMEOFFSET(7) NULL,
    [VerifiedAt] DATETIMEOFFSET(7) NULL,
    [Language] TINYINT NOT NULL,
    [CredentialVersion] INT NOT NULL CONSTRAINT [DF_User_CredentialVersion] DEFAULT (0),

    CONSTRAINT [PK_User] PRIMARY KEY ([Id]),
    CONSTRAINT [UQ_User_Email] UNIQUE ([Email])
);

CREATE INDEX [IX_User_UnverifiedCleanup] ON [dbo].[User] ([Role], [RegisteredAt], [Id])
    INCLUDE ([VerifiedAt]) WHERE [VerifiedAt] IS NULL;
