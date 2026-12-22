using Forge.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Forge.Api.Tests;

/// <summary>
/// Marks a test that requires a real PostgreSQL server. When FORGE_TEST_POSTGRES is not set
/// the test is reported as skipped so the default unit test run stays self-contained.
/// </summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public const string EnvironmentVariable = "FORGE_TEST_POSTGRES";

    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            Skip = $"Teste de integração PostgreSQL ignorado: defina {EnvironmentVariable} com uma connection string com permissão para CREATE DATABASE.";
        }
    }

    public static string? ConnectionString => Environment.GetEnvironmentVariable(EnvironmentVariable);
}

/// <summary>
/// Creates an isolated, throwaway PostgreSQL database per test, applies the real EF Core migrations
/// and drops the database (terminating leftover sessions) on dispose.
/// </summary>
public sealed class PostgresTestDatabase : IAsyncDisposable
{
    private readonly string _maintenanceConnectionString;
    private readonly string _databaseName;

    private PostgresTestDatabase(string maintenanceConnectionString, string databaseName, string connectionString)
    {
        _maintenanceConnectionString = maintenanceConnectionString;
        _databaseName = databaseName;
        ConnectionString = connectionString;
    }

    public string ConnectionString { get; }

    public string DatabaseName => _databaseName;

    public static async Task<PostgresTestDatabase> CreateAsync()
    {
        var configured = PostgresFactAttribute.ConnectionString;
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException(
                $"Defina {PostgresFactAttribute.EnvironmentVariable} com a connection string administrativa do PostgreSQL de testes.");
        }

        var baseBuilder = new NpgsqlConnectionStringBuilder(configured);
        var maintenanceDatabase = string.IsNullOrWhiteSpace(baseBuilder.Database) ? "postgres" : baseBuilder.Database;

        var maintenanceBuilder = new NpgsqlConnectionStringBuilder(configured)
        {
            Database = maintenanceDatabase,
            Pooling = false,
        };
        var maintenanceConnectionString = maintenanceBuilder.ConnectionString;

        // 9 + 32 hex chars = 41 chars, safely below PostgreSQL's 63-byte identifier limit.
        var databaseName = $"forge_it_{Guid.NewGuid():N}";

        await using (var connection = new NpgsqlConnection(maintenanceConnectionString))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
            await create.ExecuteNonQueryAsync();
        }

        var testBuilder = new NpgsqlConnectionStringBuilder(configured)
        {
            Database = databaseName,
            Pooling = false,
        };

        return new PostgresTestDatabase(maintenanceConnectionString, databaseName, testBuilder.ConnectionString);
    }

    public AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new AppDbContext(options);
    }

    public async Task MigrateAsync()
    {
        await using var context = CreateContext();
        await context.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();

        await using var connection = new NpgsqlConnection(_maintenanceConnectionString);
        await connection.OpenAsync();

        await using (var terminate = new NpgsqlCommand(
            "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @name AND pid <> pg_backend_pid()",
            connection))
        {
            terminate.Parameters.AddWithValue("name", _databaseName);
            await terminate.ExecuteNonQueryAsync();
        }

        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }
}
