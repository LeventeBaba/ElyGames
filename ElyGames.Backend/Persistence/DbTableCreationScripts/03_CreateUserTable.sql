CREATE TABLE [dbo].[User]
(
    [Id] UNIQUEIDENTIFIER NOT NULL,
    [Email] NVARCHAR(254) NOT NULL,
    [Username] NVARCHAR(32) COLLATE Latin1_General_100_CI_AS NOT NULL,
    [PublicUsername] NVARCHAR(32) NULL,
    [PasswordHash] VARBINARY(MAX) NOT NULL,
    [PasswordSalt] VARBINARY(MAX) NOT NULL,
    [Role] TINYINT NOT NULL,
    [Language] TINYINT NOT NULL,
    [CredentialVersion] INT NOT NULL CONSTRAINT [DF_User_CredentialVersion] DEFAULT (0),

    CONSTRAINT [PK_User] PRIMARY KEY ([Id]),
    CONSTRAINT [UQ_User_Email] UNIQUE ([Email]),
    CONSTRAINT [UQ_User_Username] UNIQUE ([Username])
);

CREATE INDEX [IX_User_Role] ON [dbo].[User] ([Role], [Id]);
