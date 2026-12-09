using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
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
    public async Task With_redis_the_consent_page_shows_a_stored_scope_from_the_cache_and_its_change_at_once()
    {
        var connectionString = await database.CreateDatabaseAsync();
        var settings = RedisSettings(redis.ConnectionString);
        await using var writer = await StartAdminAsync(database, connectionString, settings: settings);
        await using var reader = await StartAdminAsync(database, connectionString, settings: settings);
        using var admin = writer.CreateBrowser();
        var token = await AdminTokenAsync(admin);
        await WriteAsync(admin, HttpMethod.Post, "/api/v1/scopes", token, new { name = "orders.read", displayName = "Read orders", description = "See the orders you placed" });
        await WriteAsync(admin, HttpMethod.Post, "/api/v1/scopes", token, new { name = "inventory.write" });
        await WriteAsync(admin, HttpMethod.Post, "/api/v1/clients", token, WebClient(ClientId, "openid", "orders.read", "inventory.write"));
        using var browser = await SignedInBrowserAsync(reader, "ada@example.com");

        var before = await ConsentScopesAsync(browser);
        var cached = await reader.Services.GetRequiredService<IDistributedCache>().GetAsync("v1:scope:orders.read", Cancellation);
        var unnamedCached = await reader.Services.GetRequiredService<IDistributedCache>().GetAsync("v1:scope:inventory.write", Cancellation);
        var openidCached = await reader.Services.GetRequiredService<IDistributedCache>().GetAsync("v1:scope:openid", Cancellation);
        await WriteAsync(admin, HttpMethod.Put, "/api/v1/scopes/orders.read", token, new { displayName = "View orders", description = "List and open your orders" });
        var after = await ConsentScopesAsync(browser);

        Assert.Contains("Read orders | See the orders you placed", before);
        Assert.Contains("inventory.write", before);
        Assert.NotNull(cached);
        Assert.NotNull(unnamedCached);
        Assert.Null(openidCached);
        Assert.Contains("View orders | List and open your orders", after);
        Assert.Contains("inventory.write", after);
        Assert.DoesNotContain("Read orders | See the orders you placed", after);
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

    // Each scope of the consent page as its display text, with its description after a bar.
    private static async Task<string[]> ConsentScopesAsync(HttpClient browser)
    {
        using var response = await browser.GetAsync(AuthorizePath(ClientId, "openid orders.read inventory.write", NewPkce()), Cancellation);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Cancellation));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return
        [
            .. Regex.Matches(html, "<li>(.*?)</li>", RegexOptions.Singleline)
                .Select(item => Regex.Replace(item.Groups[1].Value.Replace("<span class=\"hint\">", " | ", StringComparison.Ordinal), "<[^>]+>", string.Empty))
                .Select(text => Regex.Replace(text, @"\s+", " ").Trim()),
        ];
    }

    private static Task<HttpResponseMessage> AuthorizeAsync(HttpClient browser) =>
        browser.GetAsync(AuthorizePath(ClientId, "openid", NewPkce()), Cancellation);
}
