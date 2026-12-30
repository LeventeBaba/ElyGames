CREATE TABLE [dbo].[EmailRetryQueueItem]
(
    [Id] UNIQUEIDENTIFIER NOT NULL,
    [UserId] UNIQUEIDENTIFIER NULL,
    [ProtectedMessage] VARBINARY(MAX) NOT NULL,
    [CreatedAt] DATETIMEOFFSET(7) NOT NULL,
    [LastTriedSendingAt] DATETIMEOFFSET(7) NOT NULL,
    [NextAttemptAt] DATETIMEOFFSET(7) NOT NULL,
    [ExpiresAt] DATETIMEOFFSET(7) NULL,
    [RetryCount] INT NOT NULL,
    [LeaseId] UNIQUEIDENTIFIER NULL,
    [LeaseExpiresAt] DATETIMEOFFSET(7) NULL,

    CONSTRAINT [PK_EmailRetryQueueItem] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_EmailRetryQueueItem_User] FOREIGN KEY ([UserId]) REFERENCES [dbo].[User] ([Id])
        ON DELETE NO ACTION
);

CREATE INDEX [IX_EmailRetryQueueItem_NextAttemptAt] ON [dbo].[EmailRetryQueueItem]
    ([NextAttemptAt], [LastTriedSendingAt], [CreatedAt], [Id]);
CREATE INDEX [IX_EmailRetryQueueItem_CreatedAt] ON [dbo].[EmailRetryQueueItem] ([CreatedAt], [Id]);
CREATE INDEX [IX_EmailRetryQueueItem_UserId] ON [dbo].[EmailRetryQueueItem] ([UserId]);
