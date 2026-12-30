CREATE TABLE [dbo].[VerificationCode]
(
    [Id] UNIQUEIDENTIFIER NOT NULL,
    [Code] NVARCHAR(256) NOT NULL,
    [ExpiresAt] DATETIMEOFFSET(7) NOT NULL,
    [Type] TINYINT NOT NULL,
    [UserId] UNIQUEIDENTIFIER NOT NULL,

    CONSTRAINT [PK_VerificationCode] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_VerificationCode_User] FOREIGN KEY ([UserId]) REFERENCES [dbo].[User] ([Id])
        ON DELETE NO ACTION
);

CREATE INDEX [IX_VerificationCode_UserId_Type_ExpiresAt] ON [dbo].[VerificationCode]
    ([UserId], [Type], [ExpiresAt] DESC, [Id]);
CREATE INDEX [IX_VerificationCode_Code_Type] ON [dbo].[VerificationCode] ([Code], [Type])
    INCLUDE ([UserId], [ExpiresAt]);
CREATE INDEX [IX_VerificationCode_ExpiresAt] ON [dbo].[VerificationCode] ([ExpiresAt]);
