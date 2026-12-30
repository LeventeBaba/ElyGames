CREATE TABLE [dbo].[LogRetentionSettings]
(
    [SingletonId] TINYINT NOT NULL,
    [AutomaticDeletionEnabled] BIT NOT NULL,
    [RetentionSeconds] BIGINT NOT NULL,

    CONSTRAINT [PK_LogRetentionSettings] PRIMARY KEY ([SingletonId]),
    CONSTRAINT [CK_LogRetentionSettings_SingletonId] CHECK ([SingletonId] = 1),
    CONSTRAINT [CK_LogRetentionSettings_RetentionSeconds] CHECK ([RetentionSeconds] BETWEEN 1 AND 922337203685)
);

INSERT INTO [dbo].[LogRetentionSettings] ([SingletonId], [AutomaticDeletionEnabled], [RetentionSeconds])
VALUES (1, 1, 604800);
