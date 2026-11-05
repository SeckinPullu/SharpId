using System.Data.Common;
using DotNet.Testcontainers.Containers;
using Microsoft.Data.SqlClient;
using Npgsql;
using Testcontainers.MsSql;
using Testcontainers.PostgreSql;

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>One database server shared by a test class, with a new database per test.</summary>
public abstract class DatabaseFixture(IDatabaseContainer container) : IAsyncLifetime
{
    public abstract string Provider { get; }

    public abstract string UnreachableConnectionString { get; }

    public async ValueTask InitializeAsync() => await ((IContainer)container).StartAsync();

    public async ValueTask DisposeAsync()
    {
        await ((IContainer)container).DisposeAsync();
        GC.SuppressFinalize(this);
    }

    public async Task<string> CreateDatabaseAsync()
    {
        var name = "t" + Guid.NewGuid().ToString("N");

        await using (var connection = CreateConnection(container.GetConnectionString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE {name}";
            await command.ExecuteNonQueryAsync();
        }

        return WithDatabase(container.GetConnectionString(), name);
    }

    public async Task<T?> ScalarAsync<T>(string connectionString, string sql)
    {
        await using var connection = CreateConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync();

        return value is null or DBNull ? default : (T)Convert.ChangeType(value, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    }

    public abstract string Quote(string identifier);

    protected abstract DbConnection CreateConnection(string connectionString);

    protected abstract string WithDatabase(string connectionString, string database);
}

public sealed class PostgreSqlFixture() : DatabaseFixture(new PostgreSqlBuilder("postgres:17-alpine").Build())
{
    public override string Provider => "PostgreSql";

    public override string UnreachableConnectionString => "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=1";

    public override string Quote(string identifier) => $"\"{identifier}\"";

    protected override DbConnection CreateConnection(string connectionString) => new NpgsqlConnection(connectionString);

    protected override string WithDatabase(string connectionString, string database) =>
        new NpgsqlConnectionStringBuilder(connectionString) { Database = database }.ConnectionString;
}

public sealed class SqlServerFixture() : DatabaseFixture(new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build())
{
    public override string Provider => "SqlServer";

    public override string UnreachableConnectionString => "Server=127.0.0.1,1;Database=x;User Id=x;Password=x;Connect Timeout=1;TrustServerCertificate=True";

    public override string Quote(string identifier) => $"[{identifier}]";

    protected override DbConnection CreateConnection(string connectionString) => new SqlConnection(connectionString);

    protected override string WithDatabase(string connectionString, string database) =>
        new SqlConnectionStringBuilder(connectionString) { InitialCatalog = database }.ConnectionString;
}
