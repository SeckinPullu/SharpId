using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;

namespace SharpId.Api.IntegrationTests;

public abstract partial class AccountTests(DatabaseFixture database)
{
    private const string Password = "Sharp-Id-2026";
    private const string InvalidCredentials = "Invalid email or password.";
    private const string SessionCookie = "__Host-sharpid=";
    private static readonly TimeSpan LogWriteTimeout = TimeSpan.FromSeconds(30);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Registration_stores_ciphertext_and_a_blind_index_and_signs_in()
    {
        var (factory, connectionString) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();

        using var response = await RegisterAsync(browser, "Ada.Lovelace@Example.com");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith(SessionCookie, StringComparison.Ordinal));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("expires", cookie, StringComparison.OrdinalIgnoreCase);

        var rawEmail = await UserColumnAsync(connectionString, "Email");
        Assert.DoesNotContain("lovelace", rawEmail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Ada.Lovelace@Example.com", EncryptionTestDbContext.CreateEncryptor(TestSecrets.MasterSecret).Decrypt(rawEmail!, "User.Email"));
        Assert.Equal(44, (await UserColumnAsync(connectionString, "EmailIndex"))!.Length);
        Assert.DoesNotContain("Sharp-Id", await UserColumnAsync(connectionString, "PasswordHash"), StringComparison.Ordinal);

        using var home = await browser.GetAsync("/", Cancellation);
        Assert.Contains("You are signed in", await home.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Login_finds_the_user_through_the_blind_index_regardless_of_case_and_spaces()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using (var registering = factory.CreateBrowser())
        {
            (await RegisterAsync(registering, "ada@example.com")).Dispose();
        }

        using var browser = factory.CreateBrowser();
        using var response = await LoginAsync(browser, "  ADA@Example.COM ", Password);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith(SessionCookie, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Login_fails_the_same_way_for_unknown_wrong_and_inactive()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using (var registering = factory.CreateBrowser())
        {
            (await RegisterAsync(registering, "active@example.com")).Dispose();
        }

        using (var registering = factory.CreateBrowser())
        {
            (await RegisterAsync(registering, "inactive@example.com")).Dispose();
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var user = await scope.ServiceProvider.GetRequiredService<IUserRepository>().FindByEmailAsync("inactive@example.com", Cancellation);
            user!.Deactivate();
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
        }

        (string Email, string Password)[] attempts =
        [
            ("nobody@example.com", Password),
            ("active@example.com", "Wrong-Pass-1"),
            ("inactive@example.com", Password),
        ];

        foreach (var (email, password) in attempts)
        {
            using var browser = factory.CreateBrowser();
            using var response = await LoginAsync(browser, email, password);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains(InvalidCredentials, await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
            Assert.False(response.Headers.TryGetValues("Set-Cookie", out var cookies)
                && cookies.Any(value => value.StartsWith(SessionCookie, StringComparison.Ordinal)));
        }
    }

    [Fact]
    public async Task Email_validation_reports_availability()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        var token = await TokenAsync(browser, "/account/register");

        Assert.True(await IsAvailableAsync(browser, token, "new@example.com"));
        Assert.False(await IsAvailableAsync(browser, token, "not-an-email"));
        Assert.False(await IsAvailableAsync(browser, token, ""));

        using (var registering = factory.CreateBrowser())
        {
            (await RegisterAsync(registering, "new@example.com")).Dispose();
        }

        Assert.False(await IsAvailableAsync(browser, token, " NEW@example.com"));
    }

    [Fact]
    public async Task A_taken_email_submitted_without_javascript_is_rejected()
    {
        var (factory, connectionString) = await StartAsync();
        await using var _ = factory;
        using (var first = factory.CreateBrowser())
        {
            (await RegisterAsync(first, "ada@example.com")).Dispose();
        }

        using var second = factory.CreateBrowser();
        using var response = await RegisterAsync(second, "Ada@Example.com");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("This email is already registered.", await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Equal(1, await database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote("Users")}"));
    }

    [Fact]
    public async Task Weak_passwords_are_rejected_with_the_rule_they_break()
    {
        var (factory, connectionString) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();

        using var response = await RegisterAsync(browser, "ada@example.com", "sharp-id-2026");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Password must contain an uppercase letter.", await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Equal(0, await database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote("Users")}"));
    }

    [Fact]
    public async Task A_registration_that_loses_the_race_is_told_the_email_is_taken_and_leaves_no_plaintext_in_logs()
    {
        var (factory, connectionString) = await StartAsync(logToDatabase: true, ForgetfulUserRepository.Replace, []);
        await using var _ = factory;
        using (var first = factory.CreateBrowser())
        {
            (await RegisterAsync(first, "ada.lovelace@example.com")).Dispose();
        }

        using var second = factory.CreateBrowser();
        using var response = await RegisterAsync(second, "Ada.Lovelace@Example.com");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("This email is already registered.", await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Equal(1, await database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote("Users")}"));

        var marker = Guid.NewGuid().ToString("N");
        factory.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SharpId.Tests").LogInformation("Marker {Marker}", marker);
        Assert.True(await WaitForLogAsync(connectionString, $"{database.Quote("Message")} LIKE '%{marker}%'"));

        Assert.True(await LogCountAsync(connectionString, $"{database.Quote("Level")} = 'Error'") > 0);
        Assert.Equal(0, await LogCountAsync(connectionString, string.Join(
            " OR ",
            new[] { "Message", "MessageTemplate", "Exception", "Properties" }
                .Select(column => $"LOWER({database.Quote(column)}) LIKE '%lovelace%'"))));
    }

    [Theory]
    [InlineData("/account/login")]
    [InlineData("/account/register")]
    [InlineData("/account/logout")]
    public async Task Forms_reject_posts_without_an_antiforgery_token(string path)
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();

        using var response = await browser.PostAsync(path, new FormUrlEncodedContent([new("Email", "ada@example.com"), new("Password", Password)]), Cancellation);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Email_validation_rejects_a_request_without_an_antiforgery_token()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();

        using var response = await browser.PostAsJsonAsync("/account/validate-email", new { email = "ada@example.com" }, Cancellation);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Disabled_registration_hides_every_register_route()
    {
        var (factory, _) = await StartAsync(("Registration:Enabled", "false"));
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        var loginPage = await browser.GetStringAsync("/account/login", Cancellation);
        var token = Token(loginPage);

        using var page = await browser.GetAsync("/account/register", Cancellation);
        using var form = await PostFormAsync(browser, "/account/register", token, ("Email", "ada@example.com"), ("Password", Password), ("ConfirmPassword", Password));
        using var validation = await PostValidationAsync(browser, token, "ada@example.com");

        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, form.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, validation.StatusCode);
        Assert.DoesNotContain("/account/register", loginPage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plain_http_development_works_once_https_is_not_required()
    {
        var (factory, _) = await StartAsync(("Server:RequireHttps", "false"), ("Server:Issuer", "http://localhost:8080"));
        await using var _ = factory;
        using var browser = factory.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("http://localhost") });

        using var response = await RegisterAsync(browser, "ada@example.com");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith("sharpid=", StringComparison.Ordinal));
        Assert.DoesNotContain("secure", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Login_page_links_to_registration_while_it_is_enabled()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();

        Assert.Contains("/account/register", await browser.GetStringAsync("/account/login", Cancellation), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://evil.example/", "/")]
    [InlineData("//evil.example/", "/")]
    [InlineData("/\\evil.example/", "/")]
    [InlineData("/connect/authorize?client_id=app", "/connect/authorize?client_id=app")]
    public async Task Only_local_return_urls_are_followed(string returnUrl, string expected)
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using (var registering = factory.CreateBrowser())
        {
            (await RegisterAsync(registering, "ada@example.com")).Dispose();
        }

        using var browser = factory.CreateBrowser();
        using var response = await LoginAsync(browser, "ada@example.com", Password, returnUrl);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Home_sends_anonymous_visitors_to_login()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();

        using var response = await browser.GetAsync("/", Cancellation);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/account/login", response.Headers.Location?.AbsolutePath);
    }

    [Fact]
    public async Task Logout_ends_the_session()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, "ada@example.com")).Dispose();
        var token = await TokenAsync(browser, "/");

        using var logout = await PostFormAsync(browser, "/account/logout", token);
        using var home = await browser.GetAsync("/", Cancellation);

        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal("/account/login", logout.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.Redirect, home.StatusCode);
    }

    [Theory]
    [InlineData(false, HttpStatusCode.Redirect)]
    [InlineData(true, HttpStatusCode.OK)]
    public async Task A_session_cookie_without_a_security_stamp_is_rejected(bool withStamp, HttpStatusCode expected)
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        var userId = await SaveUserAsync(factory, "ada@example.com");
        Claim[] claims = withStamp
            ? [new("sub", userId.ToString()), new("sharpid.security_stamp", "any-stamp")]
            : [new("sub", userId.ToString())];
        var cookie = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme).TicketDataFormat
            .Protect(new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
                CookieAuthenticationDefaults.AuthenticationScheme));
        using var browser = factory.CreateBrowser();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Add("Cookie", $"{SessionCookie}{cookie}");

        using var response = await browser.SendAsync(request, Cancellation);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(!withStamp, response.Headers.TryGetValues("Set-Cookie", out var cookies)
            && cookies.Any(value => value.StartsWith(SessionCookie + ";", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Users_record_when_they_were_created_and_last_changed()
    {
        var created = new DateTimeOffset(DateTimeOffset.UtcNow.UtcDateTime.Date, TimeSpan.Zero);
        var clock = new ManualTimeProvider(created);
        var (factory, _) = await StartAsync(services => services.AddSingleton<TimeProvider>(clock));
        await using var _ = factory;
        var id = await SaveUserAsync(factory, "ada@example.com");

        clock.Now = created.AddHours(1);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var user = await scope.ServiceProvider.GetRequiredService<IUserRepository>().FindByIdAsync(id, Cancellation);
            Assert.Equal(created, user!.CreatedAt);
            Assert.Equal(created, user.UpdatedAt);

            user.Deactivate();
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var user = await scope.ServiceProvider.GetRequiredService<IUserRepository>().FindByIdAsync(id, Cancellation);
            Assert.Equal(created, user!.CreatedAt);
            Assert.Equal(created.AddHours(1), user.UpdatedAt);
        }
    }

    private Task<(SharpIdFactory Factory, string ConnectionString)> StartAsync(params (string Key, string Value)[] settings) =>
        StartAsync(logToDatabase: false, configureServices: null, settings);

    private Task<(SharpIdFactory Factory, string ConnectionString)> StartAsync(Action<IServiceCollection> configureServices) =>
        StartAsync(logToDatabase: false, configureServices, []);

    private async Task<(SharpIdFactory Factory, string ConnectionString)> StartAsync(
        bool logToDatabase, Action<IServiceCollection>? configureServices, (string Key, string Value)[] settings)
    {
        var connectionString = await database.CreateDatabaseAsync();
        var values = new Dictionary<string, string?>
        {
            ["Database:Provider"] = database.Provider.ToString(),
            ["Database:ConnectionString"] = connectionString,
            ["Logging:Database:Enabled"] = logToDatabase.ToString(),
        };

        foreach (var (key, value) in settings)
        {
            values[key] = value;
        }

        var factory = new SharpIdFactory(values, configureServices);
        factory.CreateClient().Dispose();

        return (factory, connectionString);
    }

    private static async Task<Guid> SaveUserAsync(SharpIdFactory factory, string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var user = User.Register(email, "not-a-real-hash");
        await scope.ServiceProvider.GetRequiredService<IUserRepository>().AddAsync(user, Cancellation);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);

        return user.Id;
    }

    private static async Task<HttpResponseMessage> RegisterAsync(HttpClient browser, string email, string password = Password)
    {
        var token = await TokenAsync(browser, "/account/register");

        return await PostFormAsync(browser, "/account/register", token, ("Email", email), ("Password", password), ("ConfirmPassword", password));
    }

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient browser, string email, string password, string? returnUrl = null)
    {
        var token = await TokenAsync(browser, "/account/login");

        return await PostFormAsync(browser, "/account/login", token, ("Email", email), ("Password", password), ("ReturnUrl", returnUrl ?? string.Empty));
    }

    private static async Task<bool> IsAvailableAsync(HttpClient browser, string token, string email)
    {
        using var response = await PostValidationAsync(browser, token, email);
        response.EnsureSuccessStatusCode();

        return (await response.Content.ReadFromJsonAsync<Availability>(Cancellation))!.Available;
    }

    private static Task<HttpResponseMessage> PostValidationAsync(HttpClient browser, string token, string email)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/account/validate-email") { Content = JsonContent.Create(new { email }) };
        request.Headers.Add("RequestVerificationToken", token);

        return browser.SendAsync(request, Cancellation);
    }

    private static Task<HttpResponseMessage> PostFormAsync(HttpClient browser, string path, string token, params (string Name, string Value)[] fields) =>
        browser.PostAsync(
            path,
            new FormUrlEncodedContent(fields.Select(field => KeyValuePair.Create(field.Name, field.Value)).Append(KeyValuePair.Create("__RequestVerificationToken", token))),
            Cancellation);

    private static async Task<string> TokenAsync(HttpClient browser, string path) => Token(await browser.GetStringAsync(path, Cancellation));

    private static string Token(string html) => AntiforgeryField().Match(html) is { Success: true } match
        ? WebUtility.HtmlDecode(match.Groups[1].Value)
        : throw new InvalidOperationException("The page has no antiforgery token.");

    private Task<string?> UserColumnAsync(string connectionString, string column) =>
        database.ScalarAsync<string>(connectionString, $"SELECT {database.Quote(column)} FROM {database.Quote("Users")}");

    private Task<int> LogCountAsync(string connectionString, string filter) =>
        database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote("Logs")} WHERE {filter}");

    private async Task<bool> WaitForLogAsync(string connectionString, string filter)
    {
        var deadline = DateTimeOffset.UtcNow + LogWriteTimeout;

        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await LogCountAsync(connectionString, filter) > 0)
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), Cancellation);
        }

        return false;
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryField();

    private sealed record Availability(bool Available);
}

public sealed class PostgreSqlAccountTests(PostgreSqlFixture database)
    : AccountTests(database);

public sealed class SqlServerAccountTests(SqlServerFixture database)
    : AccountTests(database);
