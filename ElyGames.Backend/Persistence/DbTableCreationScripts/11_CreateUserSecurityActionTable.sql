CREATE TABLE [dbo].[UserSecurityAction]
(
    [Id] UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_UserSecurityAction] PRIMARY KEY,
    [UserId] UNIQUEIDENTIFIER NOT NULL,
    [Type] TINYINT NOT NULL,
    [OccurredAtUtc] DATETIMEOFFSET(7) NOT NULL,
    [Description] NVARCHAR(512) NULL,
    [DeviceId] UNIQUEIDENTIFIER NULL,
    CONSTRAINT [FK_UserSecurityAction_User] FOREIGN KEY ([UserId]) REFERENCES [dbo].[User] ([Id])
);

CREATE INDEX [IX_UserSecurityAction_User_Time] ON [dbo].[UserSecurityAction] ([UserId], [OccurredAtUtc], [Id])
    INCLUDE ([Type]);
CREATE INDEX [IX_UserSecurityAction_User_Type_Time] ON [dbo].[UserSecurityAction] ([UserId], [Type], [OccurredAtUtc], [Id]);
