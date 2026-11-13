using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;
using SharpId.Persistence.Context;

namespace SharpId.Api.IntegrationTests;

public abstract class DatabaseFoundationTests(DatabaseFixture database)
{
    private static readonly TimeSpan LogWriteTimeout = TimeSpan.FromSeconds(30);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Startup_migrates_the_database_and_reports_ready()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = CreateFactory(connectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/ready", Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(await TableExistsAsync(connectionString, "Logs"));
        Assert.Equal(ExpectedMigrationCount(factory), await MigrationCountAsync(connectionString));
    }

    [Fact]
    public async Task Disabled_auto_migration_leaves_the_database_empty_and_not_ready()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = CreateFactory(connectionString, ("Database:AutoMigrate", "false"));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/ready", Cancellation);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.False(await TableExistsAsync(connectionString, "Logs"));
    }

    [Fact]
    public async Task Replicas_starting_together_apply_migrations_once()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var first = CreateFactory(connectionString);
        await using var second = CreateFactory(connectionString);

        await Task.WhenAll(
            Task.Run(() => first.CreateClient().Dispose(), Cancellation),
            Task.Run(() => second.CreateClient().Dispose(), Cancellation));

        Assert.Equal(ExpectedMigrationCount(first), await MigrationCountAsync(connectionString));
    }

    [Fact]
    public async Task Replicas_starting_together_create_a_missing_database()
    {
        var connectionString = database.MissingDatabaseConnectionString();
        await using var first = CreateFactory(connectionString);
        await using var second = CreateFactory(connectionString);
        await using var third = CreateFactory(connectionString);

        await Task.WhenAll(
            Task.Run(() => first.CreateClient().Dispose(), Cancellation),
            Task.Run(() => second.CreateClient().Dispose(), Cancellation),
            Task.Run(() => third.CreateClient().Dispose(), Cancellation));

        Assert.Equal(ExpectedMigrationCount(first), await MigrationCountAsync(connectionString));
    }

    [Fact]
    public async Task Unreachable_database_fails_readiness_while_liveness_stays_healthy()
    {
        await using var factory = CreateFactory(database.UnreachableConnectionString, ("Database:AutoMigrate", "false"));
        using var client = factory.CreateClient();

        using var live = await client.GetAsync("/health/live", Cancellation);
        using var ready = await client.GetAsync("/health/ready", Cancellation);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
    }

    [Fact]
    public async Task Log_events_reach_the_logs_table_with_correct_columns()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = CreateFactory(connectionString);
        factory.CreateClient().Dispose();
        var marker = Guid.NewGuid().ToString("N");

        CreateLogger(factory, "SharpId.Tests").LogInformation("Marker {Marker}", marker);
        var filter = $"{database.Quote("Message")} LIKE '%{marker}%'";

        Assert.True(await WaitForRowAsync(connectionString, filter));
        Assert.Equal("Information", await SelectLogColumnAsync<string>(connectionString, "Level", filter));
        Assert.Equal("Marker {Marker}", await SelectLogColumnAsync<string>(connectionString, "MessageTemplate", filter));
        Assert.Contains(marker, await SelectLogColumnAsync<string>(connectionString, "Properties", filter));

        var ageInSeconds = (DateTimeOffset.UtcNow - await SelectLogTimestampAsync(connectionString, filter)).TotalSeconds;
        Assert.InRange(ageInSeconds, -5, LogWriteTimeout.TotalSeconds + 5);
    }

    [Fact]
    public async Task Framework_information_events_stay_out_of_the_logs_table()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = CreateFactory(connectionString);
        factory.CreateClient().Dispose();
        var logger = CreateLogger(factory, "Microsoft.Tests");
        var marker = Guid.NewGuid().ToString("N");

        logger.LogInformation("Framework {Marker}", marker);
        logger.LogWarning("Warning {Marker}", marker);

        Assert.True(await WaitForRowAsync(connectionString, $"{database.Quote("Message")} LIKE 'Warning%{marker}%'"));
        Assert.Equal(0, await database.ScalarAsync<int>(
            connectionString,
            $"SELECT COUNT(*) FROM {database.Quote("Logs")} WHERE {database.Quote("Message")} LIKE 'Framework%{marker}%'"));
    }

    [Fact]
    public async Task Disabled_database_logging_writes_no_rows()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = CreateFactory(connectionString, ("Logging:Database:Enabled", "false"));
        factory.CreateClient().Dispose();

        CreateLogger(factory, "SharpId.Tests").LogError("not stored");
        await Task.Delay(TimeSpan.FromSeconds(7), Cancellation);

        Assert.Equal(0, await database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote("Logs")}"));
    }

    [Fact]
    public async Task Repository_and_unit_of_work_persist_entities()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = CreateFactory(connectionString, ("Logging:Database:Enabled", "false"));
        factory.CreateClient().Dispose();
        var entry = new LogEntry(DateTimeOffset.UtcNow, "Warning", "saved through the repository");

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IRepository<LogEntry>>().AddAsync(entry, Cancellation);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var loaded = await scope.ServiceProvider.GetRequiredService<IRepository<LogEntry>>().FindByIdAsync(entry.Id, Cancellation);

            Assert.NotNull(loaded);
            Assert.NotSame(entry, loaded);
            Assert.Equal("saved through the repository", loaded.Message);

            scope.ServiceProvider.GetRequiredService<IRepository<LogEntry>>().Remove(loaded);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            Assert.Null(await scope.ServiceProvider.GetRequiredService<IRepository<LogEntry>>().FindByIdAsync(entry.Id, Cancellation));
        }
    }

    private static int ExpectedMigrationCount(SharpIdFactory factory)
    {
        using var scope = factory.Services.CreateScope();

        return scope.ServiceProvider.GetRequiredService<SharpIdDbContext>().Database.GetMigrations().Count();
    }

    private static ILogger CreateLogger(SharpIdFactory factory, string category) =>
        factory.Services.GetRequiredService<ILoggerFactory>().CreateLogger(category);

    private SharpIdFactory CreateFactory(string connectionString, params (string Key, string Value)[] settings)
    {
        var values = new Dictionary<string, string?>
        {
            ["Database:Provider"] = database.Provider.ToString(),
            ["Database:ConnectionString"] = connectionString,
        };

        foreach (var (key, value) in settings)
        {
            values[key] = value;
        }

        return new SharpIdFactory(values);
    }

    private async Task<bool> TableExistsAsync(string connectionString, string table) =>
        await database.ScalarAsync<int>(
            connectionString,
            $"SELECT COUNT(*) FROM information_schema.tables WHERE table_name = '{table}'") == 1;

    private Task<int> MigrationCountAsync(string connectionString) =>
        database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote("__EFMigrationsHistory")}");

    private async Task<bool> WaitForRowAsync(string connectionString, string filter)
    {
        var deadline = DateTimeOffset.UtcNow + LogWriteTimeout;
        var query = $"SELECT COUNT(*) FROM {database.Quote("Logs")} WHERE {filter}";

        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await database.ScalarAsync<int>(connectionString, query) > 0)
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), Cancellation);
        }

        return false;
    }

    private Task<T?> SelectLogColumnAsync<T>(string connectionString, string column, string filter) =>
        database.ScalarAsync<T>(connectionString, $"SELECT {database.Quote(column)} FROM {database.Quote("Logs")} WHERE {filter}");

    private async Task<DateTimeOffset> SelectLogTimestampAsync(string connectionString, string filter)
    {
        var seconds = await database.ScalarAsync<long>(
            connectionString,
            $"SELECT {database.UnixSecondsSql("Timestamp")} FROM {database.Quote("Logs")} WHERE {filter}");

        return DateTimeOffset.FromUnixTimeSeconds(seconds);
    }
}

public sealed class PostgreSqlFoundationTests(PostgreSqlFixture database)
    : DatabaseFoundationTests(database), IClassFixture<PostgreSqlFixture>;

public sealed class SqlServerFoundationTests(SqlServerFixture database)
    : DatabaseFoundationTests(database), IClassFixture<SqlServerFixture>;
