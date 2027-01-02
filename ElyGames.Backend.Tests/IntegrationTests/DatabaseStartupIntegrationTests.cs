using System.Globalization;
using System.Text.Json;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Models;
using ElyGames.Backend.Tests.Fakes;
using ElyGames.Backend.Tests.Infrastructure;
using Dapper;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElyGames.Backend.Tests.IntegrationTests;

[TestClass]
[TestCategory("Integration")]
public sealed class DatabaseStartupIntegrationTests
{
    private static readonly string[] RequiredTables =
        ["DbMetaData", "Device", "DeviceSession", "DeviceSessionRefreshToken", "DeviceProofReplay",
            "EmailRetryQueueItem", "EmailTemplate", "LogRetentionSettings", "User", "UserSecurityAction", "VerificationCode"];
    private string _connectionString = string.Empty;


    [TestInitialize]
    public async Task CreateIsolatedDatabaseAsync()
    {
        _connectionString = await SqlServerTestFixture.CreateDatabaseAsync();
    }


    [TestCleanup]
    public async Task RemoveIsolatedDatabaseAsync()
    {
        if (_connectionString.Length > 0)
        {
            await SqlServerTestFixture.DropDatabaseAsync(_connectionString);
        }
    }


    [TestMethod]
    public async Task FirstStartupInstallsTheSchemaAndRestartPreservesTheSingleMetadataRow()
    {
        await StartAndStopApiAsync();
        await using var connection = new SqlConnection(_connectionString);
        CollectionAssert.AreEquivalent(RequiredTables, await ReadTableNamesAsync(connection));

        var firstMetadata = await ReadOnlyMetadataRowAsync(connection);
        Assert.AreEqual(1, firstMetadata.SchemaVersion);
        Assert.IsNull(firstMetadata.PreviousSchemaVersion);

        var schema = await ReadSchemaShapeAsync(connection);
        Assert.IsTrue(schema.Any(entry => entry.StartsWith("column:User:CredentialVersion:int:", StringComparison.Ordinal)));
        Assert.IsTrue(schema.Any(entry => entry.StartsWith("column:User:Username:nvarchar:64:0:0:", StringComparison.Ordinal)));
        Assert.IsTrue(schema.Any(entry => entry.StartsWith("column:User:PublicUsername:nvarchar:64:0:1:", StringComparison.Ordinal)));
        Assert.IsFalse(schema.Any(entry => entry.StartsWith("column:User:LastSuccessfulLoginAt:", StringComparison.Ordinal)));
        Assert.IsFalse(schema.Any(entry => entry.StartsWith("column:User:RegisteredAt:", StringComparison.Ordinal)));
        Assert.IsFalse(schema.Any(entry => entry.StartsWith("column:User:VerifiedAt:", StringComparison.Ordinal)));
        Assert.IsTrue(schema.Any(entry => entry.StartsWith("column:UserSecurityAction:Type:tinyint:", StringComparison.Ordinal)));
        Assert.IsTrue(schema.Any(entry => entry.StartsWith("index:UserSecurityAction:IX_UserSecurityAction_User_Time:", StringComparison.Ordinal)));
        Assert.IsTrue(schema.Any(entry => entry.StartsWith("index:User:UQ_User_Username:Username:1:1:", StringComparison.Ordinal)));
        Assert.IsTrue(schema.Any(entry => entry.StartsWith("index:EmailRetryQueueItem:IX_EmailRetryQueueItem_NextAttemptAt:", StringComparison.Ordinal)));
        CollectionAssert.AreEquivalent(
            new[] { "fk:FK_EmailRetryQueueItem_User:0:0:0", "fk:FK_VerificationCode_User:0:0:0",
                "fk:FK_Device_User:0:0:0", "fk:FK_DeviceSession_Device:0:0:0",
                "fk:FK_DeviceSessionRefreshToken_Session:0:0:0", "fk:FK_UserSecurityAction_User:0:0:0" },
            schema.Where(entry => entry.StartsWith("fk:", StringComparison.Ordinal)).ToArray());
        var checks = schema.Where(entry => entry.StartsWith("check:", StringComparison.Ordinal)).ToArray();
        CollectionAssert.AreEquivalent(
            new[] { "CK_DbMetaData_SingletonId", "CK_LogRetentionSettings_SingletonId", "CK_LogRetentionSettings_RetentionSeconds",
                "CK_DeviceSession_Expiration" },
            checks.Select(check => check.Split(':')[1]).ToArray());
        Assert.IsFalse(schema.Any(entry => entry.StartsWith("trigger:", StringComparison.Ordinal)));
        await AssertDefaultLogRetentionSettingsAsync(connection);

        await StartAndStopApiAsync();

        var restartedMetadata = await ReadOnlyMetadataRowAsync(connection);
        Assert.IsNull(restartedMetadata.PreviousSchemaVersion);
        Assert.AreEqual(firstMetadata.SchemaVersion, restartedMetadata.SchemaVersion);
        Assert.AreEqual(firstMetadata.CreatedAt, restartedMetadata.CreatedAt);
        Assert.AreEqual(firstMetadata.LastUpdatedSchemaAt, restartedMetadata.LastUpdatedSchemaAt);

        var constraintError = await Assert.ThrowsExactlyAsync<SqlException>(() => connection.ExecuteAsync("""
            INSERT INTO [dbo].[DbMetaData]
                ([SingletonId], [SchemaVersion], [CreatedAt], [LastUpdatedSchemaAt], [LastUpdatedSchemaBy])
            SELECT 2, [SchemaVersion], [CreatedAt], [LastUpdatedSchemaAt], [LastUpdatedSchemaBy]
            FROM [dbo].[DbMetaData] WHERE [SingletonId] = 1;
            """));

        Assert.AreEqual(547, constraintError.Number);
        StringAssert.Contains(constraintError.Message, "CK_DbMetaData_SingletonId");
    }


    [TestMethod]
    public async Task StartupSeedsEveryTemplateAndPreservesAnEditedInactiveTemplate()
    {
        await StartAndStopApiAsync();
        await using var connection = new SqlConnection(_connectionString);
        var templates = (await connection.QueryAsync<EmailTemplate>(
            "SELECT * FROM [dbo].[EmailTemplate];")).ToArray();

        Assert.HasCount(8, templates);
        Assert.HasCount(8, templates.Select(row => (row.Type, row.Language)).Distinct().ToArray());
        Assert.IsTrue(templates.All(row => row.IsActive && !string.IsNullOrWhiteSpace(row.Subject)
            && !string.IsNullOrWhiteSpace(row.Body)));

        var preserved = templates.Single(row => row.Type == EmailTemplateType.PasswordReset && row.Language == Language.HU);
        await connection.ExecuteAsync("""
            UPDATE [dbo].[EmailTemplate] SET [Subject] = 'Custom reset subject', [IsActive] = 0 WHERE [Id] = @Id;
            """, new { preserved.Id });

        await StartAndStopApiAsync();

        var afterRestart = (await connection.QueryAsync<EmailTemplate>("SELECT * FROM [dbo].[EmailTemplate];")).ToArray();
        Assert.HasCount(8, afterRestart);
        var edited = afterRestart.Single(row => row.Type == preserved.Type && row.Language == preserved.Language);
        Assert.AreEqual(preserved.Id, edited.Id);
        Assert.AreEqual("Custom reset subject", edited.Subject);
        Assert.IsFalse(edited.IsActive);
    }


    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task StartupPreservesExistingTemplateVersions(bool active)
    {
        await StartAndStopApiAsync();
        await using var connection = new SqlConnection(_connectionString);
        await connection.ExecuteAsync("""
            INSERT INTO [dbo].[EmailTemplate]
                ([Id], [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], [IsActive], [Type], [Language])
            SELECT NEWID(), [Name], [Subject], [Body], [CreatedAt], [LastModifiedAt], @Active, [Type], [Language]
            FROM [dbo].[EmailTemplate] WHERE [Type] = @Type AND [Language] = @Language;
            """, new { Type = (byte)EmailTemplateType.RegistrationConfirmation, Language = (byte)Language.EN_US, Active = active });

        await StartAndStopApiAsync();

        var versions = (await connection.QueryAsync<bool>("""
            SELECT [IsActive] FROM [dbo].[EmailTemplate] WHERE [Type] = @Type AND [Language] = @Language;
            """, new { Type = (byte)EmailTemplateType.RegistrationConfirmation, Language = (byte)Language.EN_US })).ToArray();
        CollectionAssert.AreEquivalent(new[] { true, active }, versions);
    }


    [TestMethod]
    public async Task InvalidPendingDefaultStopsStartupAndLeavesTheTemplatesUnchanged()
    {
        await StartAndStopApiAsync();
        await using var connection = new SqlConnection(_connectionString);
        await connection.ExecuteAsync("""
            DELETE FROM [dbo].[EmailTemplate]
            WHERE [Language] = @Language AND [Type] IN (@Confirmation, @ResetSuccessful);
            """, new
        {
            Language = (byte)Language.HU,
            Confirmation = (byte)EmailTemplateType.RegistrationConfirmation,
            ResetSuccessful = (byte)EmailTemplateType.PasswordResetSuccessful
        });
        var before = (await connection.QueryAsync<Guid>("SELECT [Id] FROM [dbo].[EmailTemplate];")).ToArray();

        await using var factory = new ElyGamesApiFactory(_connectionString);
        await using var invalidDefaults = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IEmailTemplateValidationService, InvalidDefaultEmailTemplateValidationService>()));
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => invalidDefaults.CreateClient().Dispose());

        StringAssert.Contains(error.Message, "PasswordResetSuccessful/HU");
        StringAssert.Contains(error.Message, "invalid HTML, invalid placeholders");
        var after = (await connection.QueryAsync<Guid>("SELECT [Id] FROM [dbo].[EmailTemplate];")).ToArray();
        CollectionAssert.AreEquivalent(before, after);
    }


    [TestMethod]
    [DataRow("partial-schema", "schema objects already exist (dbo.[User])")]
    [DataRow("empty-metadata", "exists but has no metadata row")]
    [DataRow("newer-version", "outside the supported range")]
    [DataRow("missing-table", "required tables are missing (dbo.VerificationCode)")]
    public async Task InconsistentDatabaseStopsStartupWithoutRepairingTheSchema(string scenario, string expectedMessage)
    {
        await using var connection = new SqlConnection(_connectionString);
        await ArrangeInconsistentSchemaAsync(connection, scenario);

        var tablesBefore = await ReadTableNamesAsync(connection);
        var metadataVersionsBefore = await ReadMetadataVersionsAsync(connection, tablesBefore);

        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => StartAndStopApiAsync());
        StringAssert.Contains(error.Message, expectedMessage);

        var tablesAfter = await ReadTableNamesAsync(connection);
        CollectionAssert.AreEquivalent(tablesBefore, tablesAfter);
        CollectionAssert.AreEqual(metadataVersionsBefore, await ReadMetadataVersionsAsync(connection, tablesAfter));
    }


    [TestMethod]
    public async Task FailedSchemaInstallationRollsBackAndCanBeRetried()
    {
        await using var connection = new SqlConnection(_connectionString);
        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => StartAndStopApiAsync(failTemplateSeeding: true));

        StringAssert.Contains(error.Message, "Simulated email template seeding failure");
        Assert.IsEmpty(await ReadTableNamesAsync(connection));

        await StartAndStopApiAsync();
        CollectionAssert.AreEquivalent(RequiredTables, await ReadTableNamesAsync(connection));
        Assert.AreEqual(DbConstants.CurrentSchemaVersion, (await ReadOnlyMetadataRowAsync(connection)).SchemaVersion);
    }


    [TestMethod]
    public async Task Schema0IsRejectedWithoutChangingTheDatabase()
    {
        await StartAndStopApiAsync();
        await using var connection = new SqlConnection(_connectionString);
        var templateIds = (await connection.QueryAsync<Guid>("SELECT [Id] FROM [dbo].[EmailTemplate];")).ToArray();
        await connection.ExecuteAsync("UPDATE [dbo].[DbMetaData] SET [SchemaVersion] = 0;");

        var oldSchema = await ReadSchemaShapeAsync(connection);
        var logDirectory = Directory.CreateTempSubdirectory("ElyGamesSchemaRejection-");
        try
        {
            var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => StartAndStopApiAsync(logDirectory: logDirectory.FullName));
            StringAssert.Contains(failure.Message, "Database schema version 0 is outside the supported range 1–1.");

            var expectedEvent = LoggingConstants.DatabaseInitializationFailureEventId.ToString(CultureInfo.InvariantCulture);
            var entry = logDirectory.EnumerateFiles("elygames-*.ndjson")
                .SelectMany(file => File.ReadLines(file.FullName))
                .Select(line => JsonSerializer.Deserialize<JsonElement>(line))
                .Single(log => log.TryGetProperty("eventId", out var value) && value.ToString() == expectedEvent);
            Assert.AreEqual("Error", entry.GetProperty("level").GetString());
            Assert.AreEqual("ValidateSchema", entry.GetProperty("startupStage").GetString());
            Assert.AreEqual("0", entry.GetProperty("detectedSchemaVersion").ToString());
            Assert.AreEqual("1", entry.GetProperty("minimumSchemaVersion").ToString());
        }
        finally
        {
            logDirectory.Delete(recursive: true);
        }

        var metadata = await ReadOnlyMetadataRowAsync(connection);
        Assert.AreEqual(0, metadata.SchemaVersion);
        Assert.IsNull(metadata.PreviousSchemaVersion);
        CollectionAssert.AreEquivalent(oldSchema, await ReadSchemaShapeAsync(connection));
        CollectionAssert.AreEquivalent(templateIds, (await connection.QueryAsync<Guid>(
            "SELECT [Id] FROM [dbo].[EmailTemplate];")).ToArray());
    }


    private async Task StartAndStopApiAsync(bool failTemplateSeeding = false, string? logDirectory = null)
    {
        await using var factory = new ElyGamesApiFactory(_connectionString, failTemplateSeeding, logDirectory: logDirectory);
        using var client = factory.CreateApiClient();
    }


    private static async Task AssertDefaultLogRetentionSettingsAsync(SqlConnection connection)
    {
        var settings = await connection.QuerySingleAsync<LogRetentionSettings>("""
            SELECT [AutomaticDeletionEnabled], [RetentionSeconds] FROM [dbo].[LogRetentionSettings];
            """);
        Assert.IsTrue(settings.AutomaticDeletionEnabled);
        Assert.AreEqual(604800L, settings.RetentionSeconds);
    }


    private static async Task<string[]> ReadSchemaShapeAsync(SqlConnection connection)
    {
        var entries = await connection.QueryAsync<string>("""
            SELECT CONCAT(N'column:', t.[name], N':', c.[name], N':', TYPE_NAME(c.[user_type_id]), N':',
                c.[max_length], N':', c.[scale], N':', c.[is_nullable], N':', dc.[definition])
            FROM sys.tables AS t
            INNER JOIN sys.columns AS c ON c.[object_id] = t.[object_id]
            LEFT JOIN sys.default_constraints AS dc ON dc.[object_id] = c.[default_object_id]
            WHERE t.[schema_id] = SCHEMA_ID(N'dbo')
            UNION ALL
            SELECT CONCAT(N'index:', t.[name], N':', i.[name], N':', c.[name], N':', i.[is_unique], N':',
                ic.[key_ordinal], N':', ic.[is_descending_key], N':', ic.[is_included_column], N':', i.[filter_definition])
            FROM sys.tables AS t
            INNER JOIN sys.indexes AS i ON i.[object_id] = t.[object_id]
            INNER JOIN sys.index_columns AS ic ON ic.[object_id] = i.[object_id] AND ic.[index_id] = i.[index_id]
            INNER JOIN sys.columns AS c ON c.[object_id] = ic.[object_id] AND c.[column_id] = ic.[column_id]
            WHERE t.[schema_id] = SCHEMA_ID(N'dbo')
            UNION ALL
            SELECT CONCAT(N'fk:', [name], N':', [delete_referential_action], N':', [update_referential_action], N':', [is_not_trusted])
            FROM sys.foreign_keys WHERE [schema_id] = SCHEMA_ID(N'dbo')
            UNION ALL
            SELECT CONCAT(N'check:', [name], N':', [definition])
            FROM sys.check_constraints WHERE [schema_id] = SCHEMA_ID(N'dbo')
            UNION ALL
            SELECT CONCAT(N'trigger:', [name]) FROM sys.triggers WHERE [is_ms_shipped] = 0;
            """);
        return entries.ToArray();
    }


    private async Task ArrangeInconsistentSchemaAsync(SqlConnection connection, string scenario)
    {
        if (scenario == "partial-schema")
        {
            await connection.ExecuteAsync("CREATE TABLE [dbo].[User] ([Placeholder] int NULL);");
            return;
        }

        await StartAndStopApiAsync();

        var sql = scenario switch
        {
            "empty-metadata" => "DELETE FROM [dbo].[DbMetaData];",
            "newer-version" => "UPDATE [dbo].[DbMetaData] SET [SchemaVersion] = @NewerVersion;",
            "missing-table" => "DROP TABLE [dbo].[VerificationCode];",
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        await connection.ExecuteAsync(sql, new { NewerVersion = DbConstants.CurrentSchemaVersion + 1 });
    }


    private static async Task<string[]> ReadTableNamesAsync(SqlConnection connection)
    {
        var tables = await connection.QueryAsync<string>(
            "SELECT [name] FROM sys.tables WHERE [schema_id] = SCHEMA_ID(N'dbo');");
        return tables.ToArray();
    }


    private static Task<DbMetaData> ReadOnlyMetadataRowAsync(SqlConnection connection)
    {
        return connection.QuerySingleAsync<DbMetaData>("SELECT * FROM [dbo].[DbMetaData];");
    }


    private static async Task<int[]> ReadMetadataVersionsAsync(SqlConnection connection, string[] tableNames)
    {
        if (!tableNames.Contains("DbMetaData"))
        {
            return [];
        }

        var schemaVersions = await connection.QueryAsync<int>(
            "SELECT [SchemaVersion] FROM [dbo].[DbMetaData] ORDER BY [SingletonId];");
        return schemaVersions.ToArray();
    }
}
