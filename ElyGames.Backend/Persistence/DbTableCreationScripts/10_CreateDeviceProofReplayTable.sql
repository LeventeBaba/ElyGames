CREATE TABLE [dbo].[DeviceProofReplay]
(
    [ReplayKey] BINARY(32) NOT NULL CONSTRAINT [PK_DeviceProofReplay] PRIMARY KEY,
    [ExpiresAtUtc] DATETIMEOFFSET(7) NOT NULL
);

CREATE INDEX [IX_DeviceProofReplay_ExpiresAtUtc] ON [dbo].[DeviceProofReplay] ([ExpiresAtUtc], [ReplayKey]);
