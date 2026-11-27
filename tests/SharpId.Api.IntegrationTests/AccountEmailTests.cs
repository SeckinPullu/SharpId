using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Domain.Entities;
using static SharpId.Api.IntegrationTests.Infrastructure.AdminApiClient;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;

namespace SharpId.Api.IntegrationTests;

public abstract class AccountEmailTests(DatabaseFixture database)
{
    private const string Email = "ada.lovelace@example.com";
    private const string NewPassword = "Sharp-Id-2027";
    private const string InvalidLink = "This link is invalid or has expired.";
    private const string Confirmed = "Your email is confirmed";

    private readonly CapturingEmailSender _emails = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Registration_sends_a_confirmation_whose_link_works_once_and_only_by_post()
    {
        var (factory, connectionString) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();

        using var registered = await RegisterAsync(browser, Email);
        var token = _emails.LatestToken(Email, UserTokenPurpose.EmailConfirmation);
        var page = await browser.GetStringAsync($"/account/confirm-email?token={token}", Cancellation);
        var tokensAfterGet = await CountAsync(connectionString, "UserTokens");
        using var first = await PostWithTokenOfAsync(browser, page, "/account/confirm-email", ("Token", HiddenValue(page, "Token")));
        using var second = await PostWithTokenOfAsync(browser, page, "/account/confirm-email", ("Token", token));

        Assert.Equal(HttpStatusCode.Redirect, registered.StatusCode);
        Assert.True(SetsSession(registered));
        Assert.Equal(1, tokensAfterGet);
        Assert.Contains(Confirmed, await first.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Contains(InvalidLink, await second.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.True(await EmailConfirmedAsync(browser));
        Assert.Equal(0, await CountAsync(connectionString, "UserTokens"));
    }

    [Fact]
    public async Task Tokens_are_stored_as_their_sha256_hash_only()
    {
        var (factory, connectionString) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();

        (await RegisterAsync(browser, Email)).Dispose();
        var token = _emails.LatestToken(Email, UserTokenPurpose.EmailConfirmation);
        var stored = await database.ScalarAsync<string>(connectionString, $"SELECT {database.Quote("TokenHash")} FROM {database.Quote("UserTokens")}");

        Assert.Equal(43, token.Length);
        Assert.Equal(Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token))), stored);
        Assert.Equal("EmailConfirmation", await database.ScalarAsync<string>(connectionString, $"SELECT {database.Quote("Purpose")} FROM {database.Quote("UserTokens")}"));
    }

    [Fact]
    public async Task Links_stop_working_once_they_expire()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var (factory, _) = await StartAsync(clock: clock);
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await ForgotAsync(browser, Email);

        clock.Now += TimeSpan.FromHours(1);
        using var reset = await ResetAsync(browser, _emails.LatestToken(Email, UserTokenPurpose.PasswordReset));
        clock.Now += TimeSpan.FromHours(23);
        using var confirm = await ConfirmAsync(browser, _emails.LatestToken(Email, UserTokenPurpose.EmailConfirmation));

        Assert.Contains(InvalidLink, await reset.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Contains(InvalidLink, await confirm.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Required_confirmation_keeps_the_user_signed_out_until_the_email_is_confirmed()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var (factory, _) = await StartAsync(requireConfirmation: true, clock: clock);
        await using var _ = factory;
        using var browser = factory.CreateBrowser();

        using var registered = await RegisterAsync(browser, Email);
        var checkEmail = await registered.Content.ReadAsStringAsync(Cancellation);
        using var blocked = await LoginWithAsync(browser, Email, Password);
        var confirmPage = await blocked.Content.ReadAsStringAsync(Cancellation);
        using var wrongPassword = await LoginWithAsync(browser, Email, "Wrong-Pass-1");
        var firstToken = _emails.LatestToken(Email, UserTokenPurpose.EmailConfirmation);

        // Inside the cooldown the page answers the same and nothing is sent.
        using var tooSoon = await ResendAsync(browser, confirmPage);
        clock.Now += TimeSpan.FromMinutes(1);
        using var resent = await ResendAsync(browser, confirmPage);
        using var replaced = await ConfirmAsync(browser, firstToken);
        using var confirmed = await ConfirmAsync(browser, _emails.LatestToken(Email, UserTokenPurpose.EmailConfirmation));
        using var signedIn = await LoginWithAsync(browser, Email, Password);

        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
        Assert.Contains("Check your email", checkEmail, StringComparison.Ordinal);
        Assert.False(SetsSession(registered));
        Assert.Equal(HttpStatusCode.OK, blocked.StatusCode);
        Assert.Contains("Confirm your email", confirmPage, StringComparison.Ordinal);
        Assert.False(SetsSession(blocked));
        Assert.Contains("Invalid email or password.", await wrongPassword.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Contains("a new link is on its way", await tooSoon.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Contains("a new link is on its way", await resent.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Equal(2, _emails.Count(Email, UserTokenPurpose.EmailConfirmation));
        Assert.Contains(InvalidLink, await replaced.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Contains(Confirmed, await confirmed.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.True(SetsSession(signedIn));
    }

    [Fact]
    public async Task A_tampered_or_expired_resend_ticket_asks_the_user_to_sign_in_again_and_sends_nothing()
    {
        var (factory, _) = await StartAsync(requireConfirmation: true);
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        using var registered = await RegisterAsync(browser, Email);
        var page = await registered.Content.ReadAsStringAsync(Cancellation);
        var admin = await AdminTokenAsync(browser);
        var expired = factory.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("SharpId.Account.ConfirmationTicket").ToTimeLimitedDataProtector()
            .Protect(await UserIdAsync(browser, admin), DateTimeOffset.UtcNow.AddSeconds(-1));

        foreach (var ticket in new[] { HiddenValue(page, "Ticket") + "x", expired })
        {
            using var response = await PostWithTokenOfAsync(browser, page, "/account/resend-confirmation", ("Ticket", ticket));
            var body = await response.Content.ReadAsStringAsync(Cancellation);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("This page has expired. Sign in again to get a new link.", body, StringComparison.Ordinal);
            Assert.DoesNotContain("a new link is on its way", body, StringComparison.Ordinal);
        }

        Assert.Single(_emails.Sent);
    }

    [Fact]
    public async Task Parallel_forgot_password_requests_send_one_email()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var (factory, _) = await StartAsync(clock: clock);
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        (await ForgotAsync(browser, Email)).Dispose();
        clock.Now += TimeSpan.FromMinutes(2);
        var page = await browser.GetStringAsync("/account/forgot-password", Cancellation);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => PostWithTokenOfAsync(browser, page, "/account/forgot-password", ("Email", Email))));

        foreach (var response in responses)
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Contains("If an account uses that email", await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
            }
        }

        Assert.Equal(2, _emails.Count(Email, UserTokenPurpose.PasswordReset));
        using var reset = await ResetAsync(browser, _emails.LatestToken(Email, UserTokenPurpose.PasswordReset));
        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
    }

    [Fact]
    public async Task Two_concurrent_uses_of_one_link_give_one_success()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        var token = _emails.LatestToken(Email, UserTokenPurpose.EmailConfirmation);
        var page = await browser.GetStringAsync($"/account/confirm-email?token={token}", Cancellation);

        var bodies = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            using var response = await PostWithTokenOfAsync(browser, page, "/account/confirm-email", ("Token", token));

            return await response.Content.ReadAsStringAsync(Cancellation);
        }));

        Assert.Single(bodies, body => body.Contains(Confirmed, StringComparison.Ordinal));
        Assert.Single(bodies, body => body.Contains(InvalidLink, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_reset_confirms_the_email_ends_other_sessions_and_revokes_refresh_tokens_but_keeps_consent()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var signedIn = factory.CreateBrowser();
        using var other = factory.CreateBrowser();
        var admin = await AdminTokenAsync(signedIn);
        await WriteAsync(signedIn, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web", "openid", "offline_access"));
        (await RegisterAsync(signedIn, Email)).Dispose();
        var tokens = await SignInForTokensAsync(signedIn, "web", "openid offline_access");

        await ForgotAsync(other, Email);
        using var reset = await ResetAsync(other, _emails.LatestToken(Email, UserTokenPurpose.PasswordReset));
        using var refreshed = await PostRefreshAsync(signedIn, "web", tokens.GetProperty("refresh_token").GetString()!);
        using var authorize = await signedIn.GetAsync(AuthorizePath("web", "openid", NewPkce()), Cancellation);
        using var oldPassword = await LoginWithAsync(signedIn, Email, Password);
        using var newPassword = await LoginWithAsync(signedIn, Email, NewPassword);
        var pkce = NewPkce();
        using var again = await signedIn.GetAsync(AuthorizePath("web", "openid offline_access", pkce), Cancellation);

        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        Assert.Equal("/account/login?passwordReset=True", reset.Headers.Location?.OriginalString);
        Assert.False(SetsSession(reset));
        Assert.Contains("Your password has been changed.", await other.GetStringAsync(reset.Headers.Location, Cancellation), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, refreshed.StatusCode);
        Assert.Equal("invalid_grant", (await ReadJsonAsync(refreshed)).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        Assert.Equal("/account/login", authorize.Headers.Location?.AbsolutePath);
        Assert.True(ClearsSession(authorize));
        Assert.Equal(HttpStatusCode.OK, oldPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, newPassword.StatusCode);
        Assert.NotNull(QueryValue(again.Headers.Location, "code"));
        Assert.True(await EmailConfirmedAsync(signedIn));
    }

    [Fact]
    public async Task A_password_set_through_the_admin_api_ends_sessions_and_revokes_refresh_tokens()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        await WriteAsync(browser, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web", "openid", "offline_access"));
        (await RegisterAsync(browser, Email)).Dispose();
        var tokens = await SignInForTokensAsync(browser, "web", "openid offline_access");

        await WriteAsync(browser, HttpMethod.Post, $"/api/v1/users/{await UserIdAsync(browser, admin)}/password", admin, new { password = NewPassword });
        using var refreshed = await PostRefreshAsync(browser, "web", tokens.GetProperty("refresh_token").GetString()!);
        using var authorize = await browser.GetAsync(AuthorizePath("web", "openid", NewPkce()), Cancellation);

        Assert.Equal(HttpStatusCode.BadRequest, refreshed.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        Assert.Equal("/account/login", authorize.Headers.Location?.AbsolutePath);
        Assert.True(ClearsSession(authorize));
    }

    [Fact]
    public async Task Forgot_password_answers_the_same_for_every_email_and_mails_active_users_only()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        await WriteAsync(browser, HttpMethod.Post, "/api/v1/users", admin, new { email = "invited@example.com" });
        var inactive = (await WriteAsync(browser, HttpMethod.Post, "/api/v1/users", admin, new { email = "gone@example.com", password = Password }))
            .GetProperty("id").GetString();
        await WriteAsync(browser, HttpMethod.Post, $"/api/v1/users/{inactive}/deactivate", admin);

        var answers = new List<string>();

        foreach (var email in new[] { "invited@example.com", "gone@example.com", "nobody@example.com" })
        {
            using var response = await ForgotAsync(browser, email);
            answers.Add(await response.Content.ReadAsStringAsync(Cancellation));
        }

        using var reset = await ResetAsync(browser, _emails.LatestToken("invited@example.com", UserTokenPurpose.PasswordReset));
        using var signedIn = await LoginWithAsync(browser, "invited@example.com", NewPassword);

        Assert.Single(answers.Distinct());
        Assert.Contains("If an account uses that email", answers[0], StringComparison.Ordinal);
        Assert.Equal(["invited@example.com"], _emails.Sent.Select(email => email.To));
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
    }

    [Fact]
    public async Task A_link_for_a_deactivated_user_fails_like_any_invalid_link()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        (await RegisterAsync(browser, Email)).Dispose();
        await ForgotAsync(browser, Email);
        var id = await UserIdAsync(browser, admin);
        var resetToken = _emails.LatestToken(Email, UserTokenPurpose.PasswordReset);
        await WriteAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/deactivate", admin);
        await WriteAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/activate", admin);

        using var stale = await ResetAsync(browser, resetToken);

        Assert.Contains(InvalidLink, await stale.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Admin_sends_to_an_inactive_user_conflict_and_send_nothing()
    {
        var (factory, connectionString) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        var id = (await WriteAsync(browser, HttpMethod.Post, "/api/v1/users", admin, new { email = Email })).GetProperty("id").GetString();
        await WriteAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/deactivate", admin);

        using var confirmation = await SendAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/send-confirmation", admin);
        using var reset = await SendAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/send-password-reset", admin);

        await AssertProblemAsync(confirmation, HttpStatusCode.Conflict, "user.inactive", field: null);
        await AssertProblemAsync(reset, HttpStatusCode.Conflict, "user.inactive", field: null);
        Assert.Empty(_emails.Sent);
        Assert.Equal(0, await CountAsync(connectionString, "UserTokens"));
    }

    [Fact]
    public async Task A_changed_email_voids_the_reset_link_sent_to_the_old_one()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        (await RegisterAsync(browser, Email)).Dispose();
        await ForgotAsync(browser, Email);
        var id = await UserIdAsync(browser, admin);

        await WriteAsync(browser, HttpMethod.Put, $"/api/v1/users/{id}", admin, new { email = "augusta@example.com" });
        using var reset = await ResetAsync(browser, _emails.LatestToken(Email, UserTokenPurpose.PasswordReset));
        using var oldPassword = await LoginWithAsync(browser, "augusta@example.com", Password);

        Assert.Contains(InvalidLink, await reset.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.False((await GetJsonAsync(browser, admin, $"/api/v1/users/{id}")).GetProperty("emailConfirmed").GetBoolean());
        Assert.Equal(HttpStatusCode.Redirect, oldPassword.StatusCode);
    }

    [Fact]
    public async Task Admins_send_links_at_once_and_learn_about_unknown_users_and_confirmed_emails()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        var id = (await WriteAsync(browser, HttpMethod.Post, "/api/v1/users", admin, new { email = Email })).GetProperty("id").GetString();

        using var first = await SendAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/send-confirmation", admin);
        using var second = await SendAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/send-confirmation", admin);
        using var reset = await SendAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/send-password-reset", admin);
        using var unknown = await SendAsync(browser, HttpMethod.Post, $"/api/v1/users/{Guid.NewGuid()}/send-confirmation", admin);
        using var unknownReset = await SendAsync(browser, HttpMethod.Post, $"/api/v1/users/{Guid.NewGuid()}/send-password-reset", admin);
        (await ConfirmAsync(browser, _emails.LatestToken(Email, UserTokenPurpose.EmailConfirmation))).Dispose();
        using var confirmed = await SendAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/send-confirmation", admin);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Equal(2, _emails.Count(Email, UserTokenPurpose.EmailConfirmation));
        Assert.Equal(1, _emails.Count(Email, UserTokenPurpose.PasswordReset));
        await AssertProblemAsync(unknown, HttpStatusCode.NotFound, "user.not_found", field: null);
        await AssertProblemAsync(unknownReset, HttpStatusCode.NotFound, "user.not_found", field: null);
        await AssertProblemAsync(confirmed, HttpStatusCode.Conflict, "user.email_confirmed", field: null);
        Assert.True((await GetJsonAsync(browser, admin, $"/api/v1/users/{id}")).GetProperty("emailConfirmed").GetBoolean());
    }

    [Fact]
    public async Task Without_an_email_provider_the_send_endpoints_conflict_and_the_reset_routes_are_hidden()
    {
        await using var factory = await StartAdminAsync(database, await database.CreateDatabaseAsync());
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        var id = (await WriteAsync(browser, HttpMethod.Post, "/api/v1/users", admin, new { email = Email })).GetProperty("id").GetString();
        var loginPage = await browser.GetStringAsync("/account/login", Cancellation);

        using var confirmation = await SendAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/send-confirmation", admin);
        using var reset = await SendAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/send-password-reset", admin);

        await AssertProblemAsync(confirmation, HttpStatusCode.Conflict, "user.email_disabled", field: null);
        await AssertProblemAsync(reset, HttpStatusCode.Conflict, "user.email_disabled", field: null);
        Assert.DoesNotContain("/account/forgot-password", loginPage, StringComparison.Ordinal);

        foreach (var path in new[] { "/account/forgot-password", "/account/reset-password?token=x" })
        {
            using var page = await browser.GetAsync(path, Cancellation);
            Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        }

        foreach (var path in new[] { "/account/forgot-password", "/account/reset-password", "/account/resend-confirmation" })
        {
            using var post = await PostWithTokenOfAsync(browser, loginPage, path, ("Email", Email));
            Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        }
    }

    [Fact]
    public async Task A_changed_email_voids_the_confirmation_link_sent_to_the_old_one()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        (await RegisterAsync(browser, Email)).Dispose();
        var id = await UserIdAsync(browser, admin);

        await WriteAsync(browser, HttpMethod.Put, $"/api/v1/users/{id}", admin, new { email = "augusta@example.com" });
        using var confirm = await ConfirmAsync(browser, _emails.LatestToken(Email, UserTokenPurpose.EmailConfirmation));

        Assert.Contains(InvalidLink, await confirm.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.False((await GetJsonAsync(browser, admin, $"/api/v1/users/{id}")).GetProperty("emailConfirmed").GetBoolean());
    }

    [Fact]
    public async Task A_rejected_new_password_keeps_the_link_usable()
    {
        var (factory, _) = await StartAsync();
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await ForgotAsync(browser, Email);
        var token = _emails.LatestToken(Email, UserTokenPurpose.PasswordReset);

        using var weak = await ResetAsync(browser, token, "weak");
        var page = await weak.Content.ReadAsStringAsync(Cancellation);
        using var strong = await ResetAsync(browser, HiddenValue(page, "Token"));

        Assert.Equal(HttpStatusCode.OK, weak.StatusCode);
        Assert.Contains("Password must be 8 to 128 characters long.", page, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, strong.StatusCode);
    }

    private async Task<(SharpIdFactory Factory, string ConnectionString)> StartAsync(bool requireConfirmation = false, ManualTimeProvider? clock = null)
    {
        var connectionString = await database.CreateDatabaseAsync();
        var factory = await StartAdminAsync(
            database,
            connectionString,
            settings: CapturingEmailSender.Settings(requireConfirmation),
            configureServices: services =>
            {
                _emails.Register(services);

                if (clock is not null)
                {
                    services.AddSingleton<TimeProvider>(clock);
                }
            });

        return (factory, connectionString);
    }

    private static Task<HttpResponseMessage> ForgotAsync(HttpClient browser, string email) =>
        PostFromPageAsync(browser, "/account/forgot-password", "/account/forgot-password", ("Email", email));

    private static Task<HttpResponseMessage> ConfirmAsync(HttpClient browser, string token) =>
        PostFromPageAsync(browser, $"/account/confirm-email?token={token}", "/account/confirm-email", ("Token", token));

    private static Task<HttpResponseMessage> ResetAsync(HttpClient browser, string token, string password = NewPassword) =>
        PostFromPageAsync(
            browser, $"/account/reset-password?token={token}", "/account/reset-password",
            ("Token", token), ("Password", password), ("ConfirmPassword", password));

    private static Task<HttpResponseMessage> ResendAsync(HttpClient browser, string page) =>
        PostWithTokenOfAsync(browser, page, "/account/resend-confirmation", ("Ticket", HiddenValue(page, "Ticket")));

    private static async Task<string> UserIdAsync(HttpClient client, string admin) =>
        (await GetJsonAsync(client, admin, $"/api/v1/users?email={Email}")).GetProperty("items")[0].GetProperty("id").GetString()!;

    private static async Task<bool> EmailConfirmedAsync(HttpClient client)
    {
        var admin = await AdminTokenAsync(client);

        return (await GetJsonAsync(client, admin, $"/api/v1/users?email={Email}")).GetProperty("items")[0].GetProperty("emailConfirmed").GetBoolean();
    }

    private Task<int> CountAsync(string connectionString, string table) =>
        database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote(table)}");
}

public sealed class PostgreSqlAccountEmailTests(PostgreSqlFixture database)
    : AccountEmailTests(database);

public sealed class SqlServerAccountEmailTests(SqlServerFixture database)
    : AccountEmailTests(database);
