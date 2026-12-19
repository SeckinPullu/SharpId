using System.Data.Common;
using DotNet.Testcontainers.Containers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharpId.Application.Options;
using Testcontainers.MsSql;
using Testcontainers.PostgreSql;

// One server per provider for the whole assembly; a SQL Server per test class runs out of memory on a laptop.
[assembly: AssemblyFixture(typeof(SharpId.Api.IntegrationTests.Infrastructure.PostgreSqlFixture))]
[assembly: AssemblyFixture(typeof(SharpId.Api.IntegrationTests.Infrastructure.SqlServerFixture))]

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>One database server shared by the test assembly, with a new database per test.</summary>
public abstract class DatabaseFixture(IDatabaseContainer container) : IAsyncLifetime
{
    public abstract DatabaseProvider Provider { get; }

    public abstract string UnreachableConnectionString { get; }

    public async ValueTask InitializeAsync() => await ((IContainer)container).StartAsync();

    public async ValueTask DisposeAsync()
    {
        await ((IContainer)container).DisposeAsync();
        GC.SuppressFinalize(this);
    }

    public string MissingDatabaseConnectionString() => WithDatabase(container.GetConnectionString(), NewDatabaseName());

    public async Task<string> CreateDatabaseAsync()
    {
        var name = NewDatabaseName();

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

    /// <summary>Every row of the query, with database nulls as null.</summary>
    public async Task<List<object?[]>> RowsAsync(string connectionString, string sql)
    {
        await using var connection = CreateConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<object?[]>();

        while (await reader.ReadAsync())
        {
            var row = new object?[reader.FieldCount];

            for (var index = 0; index < row.Length; index++)
            {
                row[index] = reader.IsDBNull(index) ? null : reader.GetValue(index);
            }

            rows.Add(row);
        }

        return rows;
    }

    public async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = CreateConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    public abstract DbContextOptionsBuilder UseProvider(DbContextOptionsBuilder builder, string connectionString);

    public abstract string Quote(string identifier);

    public abstract string UnixSecondsSql(string column);

    /// <summary>A SQL expression for the database's current time minus <paramref name="days"/> days.</summary>
    public abstract string DaysAgoSql(int days);

    protected abstract DbConnection CreateConnection(string connectionString);

    protected abstract string WithDatabase(string connectionString, string database);

    private static string NewDatabaseName() => "t" + Guid.NewGuid().ToString("N");
}

// Every test class shares this server, and each host keeps its own connection pool.
public sealed class PostgreSqlFixture()
    : DatabaseFixture(new PostgreSqlBuilder("postgres:17-alpine").WithCommand("-c", "max_connections=1000").Build())
{
    public override DatabaseProvider Provider => DatabaseProvider.PostgreSql;

    public override string UnreachableConnectionString => "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=1";

    public override string Quote(string identifier) => $"\"{identifier}\"";

    public override string UnixSecondsSql(string column) => $"EXTRACT(EPOCH FROM {Quote(column)})::bigint";

    public override string DaysAgoSql(int days) => $"now() - interval '{days} days'";

    public override DbContextOptionsBuilder UseProvider(DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseNpgsql(connectionString);

    protected override DbConnection CreateConnection(string connectionString) => new NpgsqlConnection(connectionString);

    protected override string WithDatabase(string connectionString, string database) =>
        new NpgsqlConnectionStringBuilder(connectionString) { Database = database }.ConnectionString;
}

public sealed class SqlServerFixture() : DatabaseFixture(new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build())
{
    public override DatabaseProvider Provider => DatabaseProvider.SqlServer;

    public override string UnreachableConnectionString => "Server=127.0.0.1,1;Database=x;User Id=x;Password=x;Connect Timeout=1;TrustServerCertificate=True";

    public override string Quote(string identifier) => $"[{identifier}]";

    public override string UnixSecondsSql(string column) =>
        $"DATEDIFF_BIG(SECOND, '1970-01-01T00:00:00+00:00', {Quote(column)})";

    public override string DaysAgoSql(int days) => $"DATEADD(day, -{days}, SYSDATETIMEOFFSET())";

    public override DbContextOptionsBuilder UseProvider(DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseSqlServer(connectionString);

    protected override DbConnection CreateConnection(string connectionString) => new SqlConnection(connectionString);

    protected override string WithDatabase(string connectionString, string database) =>
        new SqlConnectionStringBuilder(connectionString) { InitialCatalog = database }.ConnectionString;
}
