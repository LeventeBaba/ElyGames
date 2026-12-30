namespace ElyGames.Backend.Models;

public class DbMetaData
{
    public required int SchemaVersion { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public required DateTimeOffset LastUpdatedSchemaAt { get; set; }
    public required string LastUpdatedSchemaBy { get; set; }
    public int? PreviousSchemaVersion { get; set; }
    public string? SchemaUpdateNotes { get; set; }
}