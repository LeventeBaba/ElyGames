CREATE TABLE [dbo].[DbMetaData]
(
    [SingletonId] TINYINT NOT NULL,
    [SchemaVersion] INT NOT NULL,
    [CreatedAt] DATETIMEOFFSET(7) NOT NULL,
    [LastUpdatedSchemaAt] DATETIMEOFFSET(7) NOT NULL,
    [LastUpdatedSchemaBy] NVARCHAR(256) NOT NULL,
    [PreviousSchemaVersion] INT NULL,
    [SchemaUpdateNotes] NVARCHAR(MAX) NULL,

    CONSTRAINT [PK_DbMetaData] PRIMARY KEY ([SingletonId]),
    CONSTRAINT [CK_DbMetaData_SingletonId] CHECK ([SingletonId] = 1)
);
