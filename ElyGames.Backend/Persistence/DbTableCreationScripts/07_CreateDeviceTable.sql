CREATE TABLE [dbo].[Device]
(
    [Id] UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_Device] PRIMARY KEY,
    [UserId] UNIQUEIDENTIFIER NOT NULL,
    [KeyThumbprint] BINARY(32) NOT NULL,
    [LastSignedInAtUtc] DATETIMEOFFSET(7) NOT NULL,
    CONSTRAINT [FK_Device_User] FOREIGN KEY ([UserId]) REFERENCES [dbo].[User] ([Id]),
    CONSTRAINT [UQ_Device_User_Key] UNIQUE ([UserId], [KeyThumbprint])
);

CREATE INDEX [IX_Device_LastSignedInAtUtc] ON [dbo].[Device] ([LastSignedInAtUtc], [Id]) INCLUDE ([UserId]);
