using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain;
using SharpId.Domain.Entities;
using static SharpId.Api.IntegrationTests.Infrastructure.AdminApiClient;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;

namespace SharpId.Api.IntegrationTests;

public abstract class LockoutTests(DatabaseFixture database)
{
    private const string Email = "ada.lovelace@example.com";
    private const string WrongPassword = "Wrong-Pass-1";
    private const string InvalidCredentials = "Invalid email or password.";
    private const int MaxFailedAttempts = 3;

    private readonly CapturingEmailSender _emails = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_lockout_holds_across_hosts_sharing_the_database()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var first = await StartAsync(connectionString);
        await using var second = await StartAsync(connectionString);
        using var firstBrowser = first.CreateBrowser();
        using var secondBrowser = second.CreateBrowser();
        (await RegisterAsync(firstBrowser, Email)).Dispose();

        await FailAsync(firstBrowser, MaxFailedAttempts - 1);
        await FailAsync(secondBrowser, 1);
        using var onFirst = await LoginWithAsync(firstBrowser, Email, Password);
        using var onSecond = await LoginWithAsync(secondBrowser, Email, Password);

        await AssertRejectedAsync(onFirst);
        await AssertRejectedAsync(onSecond);
        Assert.Equal(MaxFailedAttempts, await UserValueAsync<int>(connectionString, "AccessFailedCount"));
        Assert.Equal(1, await database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {Users} WHERE {database.Quote("LockoutEnd")} IS NOT NULL"));
    }

    [Fact]
    public async Task Parallel_wrong_passwords_on_two_hosts_all_count()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var first = await StartAsync(connectionString, ("Lockout:MaxFailedAttempts", "5"));
        await using var second = await StartAsync(connectionString, ("Lockout:MaxFailedAttempts", "5"));
        using (var registering = first.CreateBrowser())
        {
            (await RegisterAsync(registering, Email)).Dispose();
        }

        var browsers = new[] { first, first, second, second }.Select(host => host.CreateBrowser()).ToList();

        try
        {
            var responses = await Task.WhenAll(browsers.Select(browser => LoginWithAsync(browser, Email, WrongPassword)));

            foreach (var response in responses)
            {
                await AssertRejectedAsync(response);
                response.Dispose();
            }
        }
        finally
        {
            browsers.ForEach(browser => browser.Dispose());
        }

        Assert.Equal(4, await UserValueAsync<int>(connectionString, "AccessFailedCount"));
        Assert.Equal(0, await database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {Users} WHERE {database.Quote("LockoutEnd")} IS NOT NULL"));

        using var browserAfter = second.CreateBrowser();
        await FailAsync(browserAfter, 1);
        using var locked = await LoginWithAsync(browserAfter, Email, Password);

        await AssertRejectedAsync(locked);
    }

    [Fact]
    public async Task A_locked_out_user_gets_the_answer_of_a_wrong_password_and_an_unknown_email()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = await StartAsync(connectionString);
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await FailAsync(browser, MaxFailedAttempts);

        using var right = await LoginWithAsync(browser, Email, Password);
        using var wrong = await LoginWithAsync(browser, Email, WrongPassword);
        using var unknown = await LoginWithAsync(browser, "nobody@example.com", Password);

        foreach (var response in new[] { right, wrong, unknown })
        {
            var page = await AssertRejectedAsync(response);
            Assert.DoesNotContain("lock", page, StringComparison.OrdinalIgnoreCase);
        }

        // Attempts during the lockout are not counted.
        Assert.Equal(MaxFailedAttempts, await UserValueAsync<int>(connectionString, "AccessFailedCount"));
    }

    [Fact]
    public async Task The_lockout_ends_after_its_duration_and_the_right_password_clears_the_count()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = await StartAsync(connectionString, clock);
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await FailAsync(browser, MaxFailedAttempts);

        clock.Now += TimeSpan.FromMinutes(14);
        using var during = await LoginWithAsync(browser, Email, Password);
        clock.Now += TimeSpan.FromMinutes(1);
        using var after = await LoginWithAsync(browser, Email, Password);

        await AssertRejectedAsync(during);
        Assert.Equal(HttpStatusCode.Redirect, after.StatusCode);
        Assert.Equal(0, await UserValueAsync<int>(connectionString, "AccessFailedCount"));
        Assert.Equal(0, await database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {Users} WHERE {database.Quote("LockoutEnd")} IS NOT NULL"));
    }

    [Fact]
    public async Task A_password_reset_lifts_the_lockout()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = await StartAsync(connectionString);
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await FailAsync(browser, MaxFailedAttempts);

        (await PostFromPageAsync(browser, "/account/forgot-password", "/account/forgot-password", ("Email", Email))).Dispose();
        var token = _emails.LatestToken(Email, UserTokenPurpose.PasswordReset);
        using var reset = await PostFromPageAsync(
            browser, $"/account/reset-password?token={token}", "/account/reset-password",
            ("Token", token), ("Password", "Sharp-Id-2027"), ("ConfirmPassword", "Sharp-Id-2027"));
        using var signIn = await LoginWithAsync(browser, Email, "Sharp-Id-2027");

        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, signIn.StatusCode);
        Assert.True(SetsSession(signIn));
    }

    [Fact]
    public async Task An_admin_sees_the_lockout_and_unlocks_the_user()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = await StartAsync(connectionString);
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        (await RegisterAsync(browser, Email)).Dispose();
        var id = await UserIdAsync(browser, admin);
        var before = await GetJsonAsync(browser, admin, $"/api/v1/users/{id}");
        await FailAsync(browser, MaxFailedAttempts);

        var locked = await GetJsonAsync(browser, admin, $"/api/v1/users/{id}");
        using var unlock = await SendAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/unlock", admin);
        var unlocked = await GetJsonAsync(browser, admin, $"/api/v1/users/{id}");
        using var signIn = await LoginWithAsync(browser, Email, Password);

        Assert.Equal(JsonValueKind.Null, before.GetProperty("lockedUntil").ValueKind);
        Assert.True(locked.GetProperty("lockedUntil").GetDateTimeOffset() > DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.NoContent, unlock.StatusCode);
        Assert.Equal(JsonValueKind.Null, unlocked.GetProperty("lockedUntil").ValueKind);
        Assert.Equal(HttpStatusCode.Redirect, signIn.StatusCode);
        Assert.Equal(0, await UserValueAsync<int>(connectionString, "AccessFailedCount"));
    }

    [Fact]
    public async Task Unlocking_an_unknown_user_is_not_found()
    {
        await using var factory = await StartAsync(await database.CreateDatabaseAsync());
        using var client = factory.CreateBrowser();
        var admin = await AdminTokenAsync(client);

        using var response = await SendAsync(client, HttpMethod.Post, $"/api/v1/users/{Guid.NewGuid()}/unlock", admin);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "user.not_found", field: null);
    }

    [Fact]
    public async Task A_password_set_through_the_admin_api_lifts_the_lockout()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = await StartAsync(connectionString);
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        (await RegisterAsync(browser, Email)).Dispose();
        await FailAsync(browser, MaxFailedAttempts);

        await WriteAsync(browser, HttpMethod.Post, $"/api/v1/users/{await UserIdAsync(browser, admin)}/password", admin, new { password = "Sharp-Id-2027" });
        using var signIn = await LoginWithAsync(browser, Email, "Sharp-Id-2027");

        Assert.Equal(HttpStatusCode.Redirect, signIn.StatusCode);
    }

    [Fact]
    public async Task Writes_to_a_user_read_before_a_failed_sign_in_conflict()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = await StartAsync(connectionString);
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        (await RegisterAsync(browser, Email)).Dispose();
        var id = await UserIdAsync(browser, admin);

        await using var scope = factory.Services.CreateAsyncScope();
        var stale = await scope.ServiceProvider.GetRequiredService<IUserRepository>()
            .FindByIdAsync(Guid.Parse(id), Cancellation);
        await FailAsync(browser, 1);
        stale!.UpdateProfile("Ada", null, null);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation));
    }

    [Fact]
    public async Task Twenty_parallel_wrong_passwords_all_answer_normally_and_lock_the_user()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = await StartAsync(connectionString, ("Lockout:MaxFailedAttempts", "5"));
        using (var registering = factory.CreateBrowser())
        {
            (await RegisterAsync(registering, Email)).Dispose();
        }

        var browsers = Enumerable.Range(0, 20).Select(_ => factory.CreateBrowser()).ToList();

        try
        {
            var responses = await Task.WhenAll(browsers.Select(browser => LoginWithAsync(browser, Email, WrongPassword)));

            foreach (var response in responses)
            {
                await AssertRejectedAsync(response);
                response.Dispose();
            }
        }
        finally
        {
            browsers.ForEach(browser => browser.Dispose());
        }

        Assert.Equal(5, await UserValueAsync<int>(connectionString, "AccessFailedCount"));
        Assert.Equal(1, await database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {Users} WHERE {database.Quote("LockoutEnd")} IS NOT NULL"));
    }

    [Fact]
    public async Task A_failure_that_loses_a_race_is_counted_on_the_user_read_again()
    {
        var connectionString = await database.CreateDatabaseAsync();
        InterferingUnitOfWork.Interference? interference = null;
        await using var factory = await StartAsync(connectionString, clock: null, services => interference = InterferingUnitOfWork.Replace(services));
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();

        interference!.Next = FailElsewhereAsync;
        await FailAsync(browser, 1);

        Assert.Equal(1, interference.Conflicts);
        Assert.Equal(2, await UserValueAsync<int>(connectionString, "AccessFailedCount"));
    }

    [Fact]
    public async Task A_right_password_that_loses_a_race_clears_the_count_on_the_user_read_again()
    {
        var connectionString = await database.CreateDatabaseAsync();
        InterferingUnitOfWork.Interference? interference = null;
        await using var factory = await StartAsync(connectionString, clock: null, services => interference = InterferingUnitOfWork.Replace(services));
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await FailAsync(browser, 1);

        interference!.Next = FailElsewhereAsync;
        using var signIn = await LoginWithAsync(browser, Email, Password);

        Assert.Equal(HttpStatusCode.Redirect, signIn.StatusCode);
        Assert.Equal(1, interference.Conflicts);
        Assert.Equal(0, await UserValueAsync<int>(connectionString, "AccessFailedCount"));
    }

    [Fact]
    public async Task Reloading_a_deleted_user_reports_that_it_is_gone()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = await StartAsync(connectionString);
        using (var browser = factory.CreateBrowser())
        {
            (await RegisterAsync(browser, Email)).Dispose();
        }

        await using var reader = factory.Services.CreateAsyncScope();
        var users = reader.ServiceProvider.GetRequiredService<IUserRepository>();
        var user = (await users.FindByEmailAsync(Email, Cancellation))!;
        var whileStored = await users.ReloadAsync(user, Cancellation);

        await using (var deleter = factory.Services.CreateAsyncScope())
        {
            var repository = deleter.ServiceProvider.GetRequiredService<IUserRepository>();
            repository.Remove((await repository.FindByIdAsync(user.Id, Cancellation))!);
            await deleter.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
        }

        Assert.True(whileStored);
        Assert.False(await users.ReloadAsync(user, Cancellation));
    }

    private string Users => database.Quote("Users");

    // Saves a wrong password from another scope, as a concurrent request on any replica would.
    private static async Task FailElsewhereAsync(IServiceProvider services)
    {
        var user = (await services.GetRequiredService<IUserRepository>().FindByEmailAsync(Email, Cancellation))!;
        user.RecordFailedSignIn(DateTimeOffset.UtcNow, new LockoutPolicy(MaxFailedAttempts, TimeSpan.FromHours(1), TimeSpan.FromMinutes(15)));
        await services.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
    }

    private async Task<SharpIdFactory> StartAsync(string connectionString, params (string Key, string Value)[] settings) =>
        await StartAsync(connectionString, clock: null, settings);

    private async Task<SharpIdFactory> StartAsync(string connectionString, ManualTimeProvider? clock, params (string Key, string Value)[] settings) =>
        await StartAsync(connectionString, clock, configureServices: null, settings);

    private async Task<SharpIdFactory> StartAsync(
        string connectionString, ManualTimeProvider? clock, Action<IServiceCollection>? configureServices, params (string Key, string Value)[] settings) =>
        await StartAdminAsync(
            database,
            connectionString,
            settings: [.. CapturingEmailSender.Settings(), ("Lockout:MaxFailedAttempts", MaxFailedAttempts.ToString(CultureInfo.InvariantCulture)), .. settings],
            configureServices: services =>
            {
                _emails.Register(services);

                if (clock is not null)
                {
                    services.AddSingleton<TimeProvider>(clock);
                }

                configureServices?.Invoke(services);
            });

    private static async Task FailAsync(HttpClient browser, int times)
    {
        for (var attempt = 0; attempt < times; attempt++)
        {
            using var response = await LoginWithAsync(browser, Email, WrongPassword);
            await AssertRejectedAsync(response);
        }
    }

    private static async Task<string> AssertRejectedAsync(HttpResponseMessage response)
    {
        var page = await response.Content.ReadAsStringAsync(Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(InvalidCredentials, page, StringComparison.Ordinal);
        Assert.False(SetsSession(response));

        return page;
    }

    private static async Task<string> UserIdAsync(HttpClient client, string admin) =>
        (await GetJsonAsync(client, admin, $"/api/v1/users?email={Email}")).GetProperty("items")[0].GetProperty("id").GetString()!;

    private Task<T?> UserValueAsync<T>(string connectionString, string column) =>
        database.ScalarAsync<T>(connectionString, $"SELECT {database.Quote(column)} FROM {Users}");
}

public sealed class PostgreSqlLockoutTests(PostgreSqlFixture database)
    : LockoutTests(database);

public sealed class SqlServerLockoutTests(SqlServerFixture database)
    : LockoutTests(database);
