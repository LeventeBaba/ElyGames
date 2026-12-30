CREATE TABLE [dbo].[DeviceSessionRefreshToken]
(
    [TokenHash] BINARY(32) NOT NULL CONSTRAINT [PK_DeviceSessionRefreshToken] PRIMARY KEY,
    [DeviceSessionId] UNIQUEIDENTIFIER NOT NULL,
    [IsUsed] BIT NOT NULL,
    CONSTRAINT [FK_DeviceSessionRefreshToken_Session] FOREIGN KEY ([DeviceSessionId]) REFERENCES [dbo].[DeviceSession] ([Id])
);

CREATE INDEX [IX_DeviceSessionRefreshToken_Session] ON [dbo].[DeviceSessionRefreshToken] ([DeviceSessionId]);
CREATE UNIQUE INDEX [UQ_DeviceSessionRefreshToken_Current] ON [dbo].[DeviceSessionRefreshToken] ([DeviceSessionId])
    WHERE [IsUsed] = 0;
