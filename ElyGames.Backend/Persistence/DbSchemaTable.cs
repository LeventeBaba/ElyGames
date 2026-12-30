namespace ElyGames.Backend.Persistence;

public sealed record DbSchemaTable(string TableName, string ScriptFileName, bool Exists, bool IsTable);
