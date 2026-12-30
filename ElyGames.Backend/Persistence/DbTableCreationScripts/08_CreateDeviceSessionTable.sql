CREATE TABLE [dbo].[DeviceSession]
(
    [Id] UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_DeviceSession] PRIMARY KEY,
    [DeviceId] UNIQUEIDENTIFIER NOT NULL CONSTRAINT [UQ_DeviceSession_Device] UNIQUE,
    [CredentialVersionAtIssue] INT NOT NULL,
    [RoleAtIssue] TINYINT NOT NULL,
    [ExpiresAtUtc] DATETIMEOFFSET(7) NOT NULL,
    [AbsoluteExpiresAtUtc] DATETIMEOFFSET(7) NOT NULL,
    CONSTRAINT [FK_DeviceSession_Device] FOREIGN KEY ([DeviceId]) REFERENCES [dbo].[Device] ([Id]),
    CONSTRAINT [CK_DeviceSession_Expiration] CHECK ([ExpiresAtUtc] <= [AbsoluteExpiresAtUtc])
);

CREATE INDEX [IX_DeviceSession_ExpiresAtUtc] ON [dbo].[DeviceSession] ([ExpiresAtUtc], [Id]) INCLUDE ([DeviceId]);
