using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using SharpId.Api.IntegrationTests.Infrastructure;
using static SharpId.Api.IntegrationTests.Infrastructure.AdminApiClient;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;

namespace SharpId.Api.IntegrationTests;

/// <summary>Limits are kept per replica in memory, so one database provider is enough.</summary>
public sealed class RateLimitingTests(PostgreSqlFixture database)
{
    private const string PeerHeader = "X-Test-Peer";
    private const string ClientAddress = "203.0.113.7";
    private static readonly TimeSpan LogWriteTimeout = TimeSpan.FromSeconds(30);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Account_posts_over_the_limit_get_a_page_with_retry_after_while_get_pages_stay_open()
    {
        var (factory, connectionString) = await StartAsync(logToDatabase: true, ("RateLimiting:Account:PermitLimit", "2"));
        await using var _ = factory;
        using var browser = Browser(factory, ClientAddress);
        var page = await browser.GetStringAsync("/account/login", Cancellation);

        using var first = await PostWithTokenOfAsync(browser, page, "/account/login", ("Email", "ada@example.com"), ("Password", Password));
        using var second = await PostWithTokenOfAsync(browser, page, "/account/register", ("Email", "ada@example.com"), ("Password", Password), ("ConfirmPassword", Password));
        using var rejected = await PostWithTokenOfAsync(browser, page, "/account/forgot-password", ("Email", "ada@example.com"));
        using var loginPage = await browser.GetAsync("/account/login", Cancellation);
        using var registerPage = await browser.GetAsync("/account/register", Cancellation);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal(60, RetryAfterSeconds(rejected));
        Assert.Equal("text/html", rejected.Content.Headers.ContentType?.MediaType);
        var rejectedPage = await rejected.Content.ReadAsStringAsync(Cancellation);
        Assert.Contains("Too many attempts. Try again in a minute.", rejectedPage, StringComparison.Ordinal);
        Assert.Contains("<html lang=\"en\">", rejectedPage, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, loginPage.StatusCode);
        Assert.Equal(HttpStatusCode.OK, registerPage.StatusCode);

        Assert.True(await WaitForLogAsync(connectionString, $"{database.Quote("Message")} LIKE '%Rate limit %Account% rejected a request to %/account/forgot-password%'"));
        Assert.Equal(0, await database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote("Logs")} WHERE "
            + string.Join(" OR ", new[] { "Message", "MessageTemplate", "Exception", "Properties" }.Select(column => $"{database.Quote(column)} LIKE '%{ClientAddress}%'"))));
    }

    [Fact]
    public async Task The_mfa_challenge_and_the_security_posts_share_the_account_limit()
    {
        var (factory, _) = await StartAsync(logToDatabase: false, ("RateLimiting:Account:PermitLimit", "1"));
        await using var _ = factory;
        using var browser = Browser(factory, ClientAddress);
        var page = await browser.GetStringAsync("/account/login", Cancellation);

        // Without a challenge the first post only sends the user back to sign in, which still counts as a request.
        using var allowed = await PostWithTokenOfAsync(browser, page, "/account/login/mfa", ("Code", "123456"));

        Assert.NotEqual(HttpStatusCode.TooManyRequests, allowed.StatusCode);

        foreach (var path in new[] { "/account/login/mfa", "/account/security/enable", "/account/security/disable", "/account/security/recovery-codes" })
        {
            using var rejected = await PostWithTokenOfAsync(browser, page, path, ("Code", "123456"));

            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
            Assert.Equal(60, RetryAfterSeconds(rejected));
            Assert.Contains("Too many attempts. Try again in a minute.", await rejected.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_page_for_rejected_forms_is_written_in_the_browsers_language_with_the_branding()
    {
        var directory = Directory.CreateTempSubdirectory("sharpid-branding-").FullName;

        try
        {
            var logo = Path.Combine(directory, "logo.svg");
            await File.WriteAllTextAsync(logo, "<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>", Cancellation);
            var (factory, _) = await StartAsync(
                logToDatabase: false,
                ("RateLimiting:Account:PermitLimit", "1"),
                ("Branding:Name", "Acme ID"),
                ("Branding:LogoPath", logo),
                ("Branding:AccentColor", "#123456"));
            await using var _ = factory;
            using var browser = Browser(factory, ClientAddress);
            browser.DefaultRequestHeaders.Add("Accept-Language", "tr-TR,tr;q=0.9");
            var page = await browser.GetStringAsync("/account/login", Cancellation);

            (await PostWithTokenOfAsync(browser, page, "/account/login", ("Email", "ada@example.com"), ("Password", Password))).Dispose();
            using var rejected = await PostWithTokenOfAsync(browser, page, "/account/login", ("Email", "ada@example.com"), ("Password", Password));
            var html = WebUtility.HtmlDecode(await rejected.Content.ReadAsStringAsync(Cancellation));

            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
            Assert.Contains("<html lang=\"tr\">", html, StringComparison.Ordinal);
            Assert.Contains("<title>Çok fazla deneme - Acme ID</title>", html, StringComparison.Ordinal);
            Assert.Contains("Çok fazla deneme yapıldı. Bir dakika sonra yeniden deneyin.", html, StringComparison.Ordinal);
            Assert.Contains("<img class=\"logo\" src=\"/branding/logo?v=", html, StringComparison.Ordinal);
            Assert.Contains("alt=\"Acme ID\"", html, StringComparison.Ordinal);
            Assert.Contains("<style>:root{--accent:#123456}", html, StringComparison.Ordinal);
            Assert.Equal(["tr"], rejected.Content.Headers.ContentLanguage);
            Assert.Contains("Accept-Language", rejected.Headers.Vary);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Email_validation_over_the_limit_gets_an_empty_answer()
    {
        var (factory, _) = await StartAsync(logToDatabase: false, ("RateLimiting:Account:PermitLimit", "1"));
        await using var _ = factory;
        using var browser = Browser(factory, ClientAddress);
        var token = Token(await browser.GetStringAsync("/account/register", Cancellation));

        using var allowed = await ValidateEmailAsync(browser, token);
        using var rejected = await ValidateEmailAsync(browser, token);

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal(60, RetryAfterSeconds(rejected));
        Assert.Empty(await rejected.Content.ReadAsByteArrayAsync(Cancellation));
    }

    [Fact]
    public async Task Token_requests_over_the_limit_get_an_empty_answer_even_when_they_would_fail()
    {
        var (factory, _) = await StartAsync(logToDatabase: false, ("RateLimiting:Token:PermitLimit", "2"), ("RateLimiting:Token:Window", "00:00:30"));
        await using var _ = factory;
        using var client = Browser(factory, ClientAddress);

        using var valid = await PostTokenAsync(client, AdminClientId, AdminSecret, ("grant_type", "client_credentials"), ("scope", AdminScope));
        using var invalid = await PostTokenAsync(client, AdminClientId, "wrong-secret", ("grant_type", "client_credentials"), ("scope", AdminScope));
        using var rejected = await PostTokenAsync(client, AdminClientId, AdminSecret, ("grant_type", "client_credentials"), ("scope", AdminScope));

        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        Assert.False(invalid.IsSuccessStatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal(30, RetryAfterSeconds(rejected));
        Assert.Empty(await rejected.Content.ReadAsByteArrayAsync(Cancellation));
    }

    [Fact]
    public async Task The_policies_count_separately()
    {
        var (factory, _) = await StartAsync(logToDatabase: false, ("RateLimiting:Account:PermitLimit", "1"), ("RateLimiting:Token:PermitLimit", "1"));
        await using var _ = factory;
        using var browser = Browser(factory, ClientAddress);

        using var login = await LoginWithAsync(browser, "ada@example.com", Password);
        using var token = await PostTokenAsync(browser, AdminClientId, AdminSecret, ("grant_type", "client_credentials"), ("scope", AdminScope));

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(HttpStatusCode.OK, token.StatusCode);
    }

    [Theory]
    [InlineData("192.0.2.1", "192.0.2.1", true)]
    [InlineData("192.0.2.1", "192.0.2.2", false)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff:ffff:ffff:ffff", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    [InlineData("192.0.2.1", "::ffff:192.0.2.1", true)]
    public async Task Clients_are_limited_by_ipv4_address_and_ipv6_64_prefix(string first, string second, bool shared)
    {
        var (factory, _) = await StartAsync(logToDatabase: false, ("RateLimiting:Token:PermitLimit", "1"));
        await using var _ = factory;
        using var firstClient = Browser(factory, first);
        using var secondClient = Browser(factory, second);

        using var allowed = await PostTokenAsync(firstClient, AdminClientId, AdminSecret, ("grant_type", "client_credentials"), ("scope", AdminScope));
        using var next = await PostTokenAsync(secondClient, AdminClientId, AdminSecret, ("grant_type", "client_credentials"), ("scope", AdminScope));

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(shared ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK, next.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Behind_a_known_proxy_each_forwarded_client_has_its_own_limit(bool trusted)
    {
        var settings = new List<(string Key, string Value)> { ("RateLimiting:Token:PermitLimit", "1") };

        if (trusted)
        {
            settings.Add(("Proxy:KnownNetworks:0", "10.0.0.0/8"));
        }

        var (factory, _) = await StartAsync(logToDatabase: false, [.. settings]);
        await using var _ = factory;
        using var firstClient = Browser(factory, "10.1.2.3");
        using var secondClient = Browser(factory, "10.1.2.3");
        firstClient.DefaultRequestHeaders.Add("X-Forwarded-For", "198.51.100.1");
        secondClient.DefaultRequestHeaders.Add("X-Forwarded-For", "198.51.100.2");

        using var allowed = await PostTokenAsync(firstClient, AdminClientId, AdminSecret, ("grant_type", "client_credentials"), ("scope", AdminScope));
        using var next = await PostTokenAsync(secondClient, AdminClientId, AdminSecret, ("grant_type", "client_credentials"), ("scope", AdminScope));

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(trusted ? HttpStatusCode.OK : HttpStatusCode.TooManyRequests, next.StatusCode);
    }

    [Fact]
    public async Task Turned_off_nothing_is_limited()
    {
        var (factory, _) = await StartAsync(
            logToDatabase: false, ("RateLimiting:Enabled", "false"), ("RateLimiting:Account:PermitLimit", "1"), ("RateLimiting:Token:PermitLimit", "1"));
        await using var _ = factory;
        using var browser = Browser(factory, ClientAddress);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var login = await LoginWithAsync(browser, "ada@example.com", Password);
            using var token = await PostTokenAsync(browser, AdminClientId, AdminSecret, ("grant_type", "client_credentials"), ("scope", AdminScope));

            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            Assert.Equal(HttpStatusCode.OK, token.StatusCode);
        }
    }

    [Fact]
    public async Task The_admin_api_is_not_limited()
    {
        var (factory, _) = await StartAsync(logToDatabase: false, ("RateLimiting:Account:PermitLimit", "1"), ("RateLimiting:Token:PermitLimit", "1"));
        await using var _ = factory;
        using var client = Browser(factory, ClientAddress);
        var admin = await AdminTokenAsync(client);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            await GetJsonAsync(client, admin, "/api/v1/users");
        }
    }

    private async Task<(SharpIdFactory Factory, string ConnectionString)> StartAsync(bool logToDatabase, params (string Key, string Value)[] settings)
    {
        var connectionString = await database.CreateDatabaseAsync();
        var factory = await StartAdminAsync(
            database,
            connectionString,
            settings: [("RateLimiting:Enabled", "true"), ("Logging:Database:Enabled", logToDatabase.ToString()), .. settings],
            configureServices: services => services.AddSingleton<IStartupFilter, PeerFromHeader>());

        return (factory, connectionString);
    }

    private static HttpClient Browser(SharpIdFactory factory, string address)
    {
        var browser = factory.CreateBrowser();
        browser.DefaultRequestHeaders.Add(PeerHeader, address);

        return browser;
    }

    private static int RetryAfterSeconds(HttpResponseMessage response) =>
        int.Parse(Assert.Single(response.Headers.GetValues("Retry-After")), CultureInfo.InvariantCulture);

    private static Task<HttpResponseMessage> ValidateEmailAsync(HttpClient browser, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/account/validate-email") { Content = JsonContent.Create(new { email = "ada@example.com" }) };
        request.Headers.Add("RequestVerificationToken", token);

        return browser.SendAsync(request, Cancellation);
    }

    private static string Token(string html) =>
        WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);

    private async Task<bool> WaitForLogAsync(string connectionString, string filter)
    {
        var deadline = DateTimeOffset.UtcNow + LogWriteTimeout;

        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote("Logs")} WHERE {filter}") > 0)
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), Cancellation);
        }

        return false;
    }

    /// <summary>Gives each request the peer address its test client names, before forwarded headers are read.</summary>
    private sealed class PeerFromHeader : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                if (context.Request.Headers[PeerHeader] is [{ } address])
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse(address);
                }

                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
