using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using SharpId.Api.IntegrationTests.Infrastructure;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static SharpId.Api.IntegrationTests.Infrastructure.AdminApiClient;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;

namespace SharpId.Api.IntegrationTests;

/// <summary>Two replicas on one database, as a deployment runs them, with each cache provider.</summary>
public sealed class CacheTests(PostgreSqlFixture database, RedisFixture redis)
{
    private const string ClientId = "web";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_redis_a_client_change_on_one_replica_reaches_the_other_at_once()
    {
        var connectionString = await database.CreateDatabaseAsync();
        var settings = RedisSettings(redis.ConnectionString);
        await using var writer = await StartAdminAsync(database, connectionString, settings: settings);
        await using var reader = await StartAdminAsync(database, connectionString, settings: settings);
        using var admin = writer.CreateBrowser();
        var token = await AdminTokenAsync(admin);
        await WriteAsync(admin, HttpMethod.Post, "/api/v1/clients", token, WebClient(ClientId, "openid"));
        using var browser = await SignedInBrowserAsync(reader, "ada@example.com");

        using var consent = await AuthorizeAsync(browser);
        var cached = await reader.Services.GetRequiredService<IDistributedCache>().GetAsync("v1:client:" + ClientId, Cancellation);
        await WriteAsync(admin, HttpMethod.Put, "/api/v1/clients/web", token, WebClient(ClientId, "openid") with { ConsentType = "Implicit" });
        using var approved = await AuthorizeAsync(browser);

        Assert.Equal(HttpStatusCode.OK, consent.StatusCode);
        Assert.NotNull(cached);
        Assert.Equal(HttpStatusCode.Redirect, approved.StatusCode);
        Assert.NotNull(QueryValue(approved.Headers.Location, "code"));
    }

    [Fact]
    public async Task With_memory_another_replica_serves_a_changed_client_until_its_entry_expires()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var writer = await StartAdminAsync(database, connectionString);
        await using var reader = await StartAdminAsync(database, connectionString);
        using var admin = writer.CreateBrowser();
        var token = await AdminTokenAsync(admin);
        await WriteAsync(admin, HttpMethod.Post, "/api/v1/clients", token, WebClient(ClientId, "openid"));
        using var readerBrowser = await SignedInBrowserAsync(reader, "ada@example.com");
        using var writerBrowser = await SignedInBrowserAsync(writer, "grace@example.com");
        (await AuthorizeAsync(readerBrowser)).Dispose();
        (await AuthorizeAsync(writerBrowser)).Dispose();

        await WriteAsync(admin, HttpMethod.Put, "/api/v1/clients/web", token, WebClient(ClientId, "openid") with { ConsentType = "Implicit" });
        using var stale = await AuthorizeAsync(readerBrowser);
        using var fresh = await AuthorizeAsync(writerBrowser);

        Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, fresh.StatusCode);
    }

    [Fact]
    public async Task With_redis_down_the_server_starts_and_signs_users_in_without_waiting_after_the_first_attempt()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = await StartAdminAsync(database, connectionString, settings: RedisSettings("127.0.0.1:1"));
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);
        using var browser = await SignedInBrowserAsync(factory, "ada@example.com");

        var first = Stopwatch.StartNew();
        using var firstAuthorize = await AuthorizeAsync(browser);
        first.Stop();
        var second = Stopwatch.StartNew();
        using var secondAuthorize = await AuthorizeAsync(browser);
        second.Stop();

        Assert.Equal(HttpStatusCode.Redirect, firstAuthorize.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, secondAuthorize.StatusCode);
        Assert.InRange(second.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(1));
        TestContext.Current.SendDiagnosticMessage($"First authorize with Redis down took {first.Elapsed}, the second {second.Elapsed}.");
    }

    private (string Key, string Value)[] RedisSettings(string connectionString) =>
    [
        ("Cache:Provider", "Redis"),
        ("Cache:ConnectionString", connectionString),
        ("Cache:InstanceName", RedisFixture.NewInstanceName()),
    ];

    private static async Task<HttpClient> SignedInBrowserAsync(SharpIdFactory factory, string email)
    {
        var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, email)).Dispose();

        return browser;
    }

    private static Task<HttpResponseMessage> AuthorizeAsync(HttpClient browser) =>
        browser.GetAsync(AuthorizePath(ClientId, "openid", NewPkce()), Cancellation);
}
