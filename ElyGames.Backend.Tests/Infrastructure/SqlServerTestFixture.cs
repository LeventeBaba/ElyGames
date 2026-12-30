using System.Security.Cryptography;
using Dapper;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace ElyGames.Backend.Tests.Infrastructure;

internal static class SqlServerTestFixture
{
    private const string Image = "mcr.microsoft.com/mssql/server:2022-CU28-GDR1-ubuntu-22.04";
    private static readonly Lazy<Task<MsSqlContainer>> Container = new(StartAsync);


    public static async Task<string> CreateDatabaseAsync()
    {
        var container = await Container.Value;
        var options = new SqlConnectionStringBuilder(container.GetConnectionString())
        {
            InitialCatalog = "master",
            Pooling = false
        };

        // This name is generated here and used as a SQL identifier.
        var databaseName = $"ElyGamesTests_{Guid.NewGuid():N}";
        await using var master = new SqlConnection(options.ConnectionString);
        await master.ExecuteAsync($"CREATE DATABASE [{databaseName}];");

        options.InitialCatalog = databaseName;
        return options.ConnectionString;
    }


    public static async Task DropDatabaseAsync(string connectionString)
    {
        var databaseName = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        if (!databaseName.StartsWith("ElyGamesTests_", StringComparison.Ordinal)
            || !Guid.TryParseExact(databaseName["ElyGamesTests_".Length..], "N", out _))
        {
            throw new InvalidOperationException("The fixture can only remove its generated test databases.");
        }

        var container = await Container.Value;
        var options = new SqlConnectionStringBuilder(container.GetConnectionString())
        {
            InitialCatalog = "master",
            Pooling = false
        };
        await using var master = new SqlConnection(options.ConnectionString);
        await master.ExecuteAsync($"DROP DATABASE IF EXISTS [{databaseName}];");
    }


    public static async Task DisposeAsync()
    {
        if (!Container.IsValueCreated)
        {
            return;
        }

        var startup = await Task.WhenAny(Container.Value);
        if (startup.IsCompletedSuccessfully)
        {
            var container = await startup;
            await container.DisposeAsync();
        }
    }


    private static async Task<MsSqlContainer> StartAsync()
    {
        MsSqlContainer? container = null;
        try
        {
            var password = $"Beaver!a1{Convert.ToHexString(RandomNumberGenerator.GetBytes(18))}";
            container = new MsSqlBuilder(Image)
                .WithPassword(password)
                .WithEnvironment("MSSQL_PID", "Developer")
                .Build();

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await container.StartAsync(timeout.Token);
            return container;
        }
        catch (Exception exception)
        {
            if (container is not null)
            {
                await container.DisposeAsync();
            }

            throw new InvalidOperationException(
                "Could not start the test SQL Server. Start Docker with Linux containers and check that it can pull the SQL Server image.",
                exception);
        }
    }
}
