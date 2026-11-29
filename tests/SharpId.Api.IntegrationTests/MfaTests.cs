using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;
using static SharpId.Api.IntegrationTests.Infrastructure.AdminApiClient;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SharpId.Api.IntegrationTests;

public abstract partial class MfaTests(DatabaseFixture database)
{
    private const string Email = "ada.lovelace@example.com";
    private const string ClientId = "mfa-app";
    private const string ChallengePath = "/account/login/mfa";
    private const string ChallengeCookie = "__Host-sharpid-mfa";
    private const string InvalidCode = "Invalid code.";
    private const string InvalidPassword = "Invalid password.";
    private const string TooManyAttempts = "Too many attempts. Try again later.";
    private const string SignInAgain = "Sign in again.";
    private const int MaxFailedAttempts = 3;
    private const int StepSeconds = 30;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Enrolling_writes_nothing_until_a_code_is_right_and_then_stores_the_secret_encrypted_and_the_codes_hashed()
    {
        var (factory, connectionString, clock) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();

        using var off = await browser.GetAsync("/account/security", Cancellation);
        using var enable = await browser.GetAsync("/account/security/enable", Cancellation);
        var page = await enable.Content.ReadAsStringAsync(Cancellation);
        var secret = SecretIn(page);

        Assert.Contains("Two-factor authentication is off", await off.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.True(enable.Headers.CacheControl?.NoStore);
        Assert.Contains("<svg", page, StringComparison.Ordinal);
        Assert.Matches("^[A-Z2-7]{32}$", secret);
        Assert.Matches("<code class=\"secret\">[A-Z2-7]{4}( [A-Z2-7]{4}){7}</code>", page);
        Assert.Equal(0, await CountSetAsync(connectionString, "TotpSecret"));

        using var wrong = await PostWithTokenOfAsync(browser, page, "/account/security/enable", ("Ticket", HiddenValue(page, "Ticket")), ("Code", "000000"));
        Assert.Contains(InvalidCode, await wrong.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Equal(0, await CountSetAsync(connectionString, "TotpSecret"));
        Assert.Equal(0, await CountAsync(connectionString, "UserRecoveryCodes"));
        Assert.Equal(0, await ValueAsync<int>(connectionString, "Users", "AccessFailedCount"));

        using var response = await PostWithTokenOfAsync(
            browser, page, "/account/security/enable", ("Ticket", HiddenValue(page, "Ticket")), ("Code", TotpCode(secret, clock.Now)));
        var shown = await response.Content.ReadAsStringAsync(Cancellation);
        var codes = CodesIn(shown);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.True(SetsSession(response));
        Assert.Equal(10, codes.Count);
        Assert.Equal(10, codes.Distinct().Count());
        Assert.DoesNotContain(secret, shown, StringComparison.Ordinal);

        var stored = await ValueAsync<string>(connectionString, "Users", "TotpSecret");
        Assert.NotNull(stored);
        Assert.DoesNotContain(secret, stored, StringComparison.Ordinal);
        Assert.Equal(clock.Now.ToUnixTimeSeconds() / StepSeconds, await ValueAsync<long>(connectionString, "Users", "LastTotpStep"));
        Assert.Equal(10, await CountAsync(connectionString, "UserRecoveryCodes"));

        foreach (var code in codes)
        {
            var canonical = code.Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
            var hash = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(canonical)));

            Assert.Equal(1, await CountAsync(connectionString, "UserRecoveryCodes", $"{database.Quote("CodeHash")} = '{hash}'"));
        }

        using var on = await browser.GetAsync("/account/security", Cancellation);
        var onPage = await on.Content.ReadAsStringAsync(Cancellation);
        Assert.Contains("Two-factor authentication is on", onPage, StringComparison.Ordinal);
        Assert.Contains("You have 10 recovery codes left.", onPage, StringComparison.Ordinal);
        Assert.DoesNotContain("Turn on", onPage, StringComparison.Ordinal);
        Assert.DoesNotContain(codes[0], onPage, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, onPage, StringComparison.Ordinal);

        var admin = await AdminTokenAsync(browser);
        var user = (await GetJsonAsync(browser, admin, $"/api/v1/users?email={Email}")).GetProperty("items")[0];
        Assert.True(user.GetProperty("mfaEnabled").GetBoolean());

        using var again = await browser.GetAsync("/account/security/enable", Cancellation);
        Assert.Contains("already on", await again.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_ticket_of_another_user_or_an_altered_one_enables_nothing()
    {
        var (factory, connectionString, clock) = await StartAsync();
        await using var host = factory;
        using var ada = factory.CreateBrowser();
        using var grace = factory.CreateBrowser();
        (await RegisterAsync(ada, Email)).Dispose();
        (await RegisterAsync(grace, "grace.hopper@example.com")).Dispose();
        var page = await ada.GetStringAsync("/account/security/enable", Cancellation);
        var ticket = HiddenValue(page, "Ticket");
        var code = TotpCode(SecretIn(page), clock.Now);

        using var foreign = await PostFromPageAsync(grace, "/account/security/enable", "/account/security/enable", ("Ticket", ticket), ("Code", code));
        using var altered = await PostFromPageAsync(ada, "/account/security/enable", "/account/security/enable", ("Ticket", ticket + "x"), ("Code", code));
        using var missing = await PostFromPageAsync(ada, "/account/security/enable", "/account/security/enable", ("Code", code));

        foreach (var response in new[] { foreign, altered, missing })
        {
            var body = await response.Content.ReadAsStringAsync(Cancellation);
            Assert.Contains("The setup expired", body, StringComparison.Ordinal);
            Assert.False(CodesIn(body).Count > 0);
        }

        Assert.Equal(0, await CountSetAsync(connectionString, "TotpSecret"));
    }

    [Fact]
    public async Task The_security_page_is_for_signed_in_users_only()
    {
        var (factory, _, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();

        foreach (var path in new[] { "/account/security", "/account/security/enable" })
        {
            using var response = await browser.GetAsync(path, Cancellation);

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("/account/login", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        }

        (await RegisterAsync(browser, Email)).Dispose();
        Assert.Contains("/account/security", await browser.GetStringAsync("/", Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sign_in_asks_for_the_code_after_the_password_and_the_session_starts_after_the_code()
    {
        var (factory, _, clock) = await StartAsync();
        await using var host = factory;
        var secret = await EnrolledSecretAsync(factory, clock);
        using var browser = factory.CreateBrowser();

        using var password = await LoginAsync(browser, Email, "/account/security");
        using var challenge = await browser.GetAsync(ChallengePath, Cancellation);
        using var early = await browser.GetAsync("/", Cancellation);
        using var passed = await PostFromPageAsync(browser, ChallengePath, ChallengePath, ("Code", FreshCode(secret, clock)));

        Assert.Equal(HttpStatusCode.Redirect, password.StatusCode);
        Assert.Equal(ChallengePath, password.Headers.Location!.OriginalString);
        Assert.False(SetsSession(password));
        Assert.True(SetsCookie(password, ChallengeCookie));
        Assert.Equal(HttpStatusCode.OK, challenge.StatusCode);
        Assert.Contains("Two-factor authentication", await challenge.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, early.StatusCode);
        Assert.Contains("/account/login", early.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, passed.StatusCode);
        Assert.Equal("/account/security", passed.Headers.Location!.OriginalString);
        Assert.True(SetsSession(passed));
        Assert.True(ClearsCookie(passed, ChallengeCookie));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/", Cancellation)).StatusCode);
    }

    [Fact]
    public async Task A_recovery_code_signs_in_once_whatever_its_dashes_spaces_and_case()
    {
        var (factory, connectionString, clock) = await StartAsync();
        await using var host = factory;
        var (_, codes) = await EnrolledAsync(factory, clock);

        using var first = await SignInWithAsync(factory, codes[0].ToUpperInvariant().Replace("-", " ", StringComparison.Ordinal));
        using var second = await SignInWithAsync(factory, codes[0]);
        using var other = await SignInWithAsync(factory, codes[1].Replace("-", string.Empty, StringComparison.Ordinal));

        Assert.True(SetsSession(first));
        Assert.Contains(InvalidCode, await second.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.False(SetsSession(second));
        Assert.True(SetsSession(other));
        Assert.Equal(8, await CountAsync(connectionString, "UserRecoveryCodes"));
    }

    [Fact]
    public async Task A_code_works_once_and_the_next_step_works_again()
    {
        var (factory, connectionString, clock) = await StartAsync();
        await using var host = factory;
        var secret = await EnrolledSecretAsync(factory, clock);
        var code = FreshCode(secret, clock);

        using var first = await SignInWithAsync(factory, code);
        using var replay = await SignInWithAsync(factory, code);
        using var next = await SignInWithAsync(factory, FreshCode(secret, clock));

        Assert.True(SetsSession(first));
        Assert.Contains(InvalidCode, await replay.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.False(SetsSession(replay));
        Assert.True(SetsSession(next));
        Assert.Equal(clock.Now.ToUnixTimeSeconds() / StepSeconds, await ValueAsync<long>(connectionString, "Users", "LastTotpStep"));
    }

    [Fact]
    public async Task A_code_one_step_off_is_accepted_and_two_steps_off_is_not()
    {
        var (factory, _, clock) = await StartAsync();
        await using var host = factory;
        var secret = await EnrolledSecretAsync(factory, clock);
        var now = clock.Now + TimeSpan.FromSeconds(StepSeconds * 3);
        clock.Now = now;

        using var ahead = await SignInWithAsync(factory, TotpCode(secret, now + TimeSpan.FromSeconds(StepSeconds)));
        using var behind = await SignInWithAsync(factory, TotpCode(secret, now - TimeSpan.FromSeconds(StepSeconds * 2)));

        Assert.True(SetsSession(ahead));
        Assert.Contains(InvalidCode, await behind.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Parallel_uses_of_one_code_let_exactly_one_through()
    {
        var (factory, connectionString, clock) = await StartAsync(("Lockout:MaxFailedAttempts", "20"));
        await using var host = factory;
        var secret = await EnrolledSecretAsync(factory, clock);
        var code = FreshCode(secret, clock);

        var responses = await ChallengeInParallelAsync(factory, Enumerable.Repeat(code, 6).ToList());

        Assert.Equal(1, responses.Count(SetsSession));
        await AssertOthersInvalidAsync(responses);
        Assert.Equal(clock.Now.ToUnixTimeSeconds() / StepSeconds, await ValueAsync<long>(connectionString, "Users", "LastTotpStep"));
    }

    [Fact]
    public async Task Parallel_uses_of_one_recovery_code_let_exactly_one_through()
    {
        var (factory, connectionString, clock) = await StartAsync(("Lockout:MaxFailedAttempts", "20"));
        await using var host = factory;
        var (_, codes) = await EnrolledAsync(factory, clock);

        var responses = await ChallengeInParallelAsync(factory, Enumerable.Repeat(codes[0], 6).ToList());

        Assert.Equal(1, responses.Count(SetsSession));
        await AssertOthersInvalidAsync(responses);
        Assert.Equal(9, await CountAsync(connectionString, "UserRecoveryCodes"));
    }

    [Fact]
    public async Task A_code_spent_by_a_concurrent_request_loses_on_the_user_read_again_without_counting()
    {
        InterferingUnitOfWork.Interference? interference = null;
        var (factory, connectionString, clock) = await StartAsync(services => interference = InterferingUnitOfWork.Replace(services));
        await using var host = factory;
        var secret = await EnrolledSecretAsync(factory, clock);
        var code = FreshCode(secret, clock);
        var step = clock.Now.ToUnixTimeSeconds() / StepSeconds;
        using var browser = factory.CreateBrowser();
        (await LoginWithAsync(browser, Email, Password)).Dispose();

        interference!.Next = async services =>
        {
            var user = (await services.GetRequiredService<IUserRepository>().FindByEmailAsync(Email, Cancellation))!;
            Assert.True(user.AcceptTotpStep(step));
            await services.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
        };
        using var response = await PostFromPageAsync(browser, ChallengePath, ChallengePath, ("Code", code));

        Assert.Contains(InvalidCode, await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.False(SetsSession(response));
        Assert.Equal(1, interference.Conflicts);
        Assert.Equal(0, await ValueAsync<int>(connectionString, "Users", "AccessFailedCount"));
    }

    [Fact]
    public async Task A_recovery_code_spent_by_a_concurrent_request_loses_on_its_row_without_counting()
    {
        InterferingUnitOfWork.Interference? interference = null;
        var (factory, connectionString, clock) = await StartAsync(services => interference = InterferingUnitOfWork.Replace(services));
        await using var host = factory;
        var (_, codes) = await EnrolledAsync(factory, clock);
        using var browser = factory.CreateBrowser();
        (await LoginWithAsync(browser, Email, Password)).Dispose();

        interference!.Next = async services =>
        {
            var user = await UserWithCodesAsync(services);
            Assert.True(user.ConsumeRecoveryCode(Hash(codes[0])));
            await services.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
        };
        using var response = await PostFromPageAsync(browser, ChallengePath, ChallengePath, ("Code", codes[0]));

        Assert.Contains(InvalidCode, await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.False(SetsSession(response));
        Assert.Equal(1, interference.Conflicts);
        Assert.Equal(0, await ValueAsync<int>(connectionString, "Users", "AccessFailedCount"));
        Assert.Equal(9, await CountAsync(connectionString, "UserRecoveryCodes"));
    }

    [Fact]
    public async Task Wrong_codes_on_the_challenge_lock_the_user_and_the_page_says_so_and_drops_the_challenge()
    {
        var (factory, connectionString, clock) = await StartAsync();
        await using var host = factory;
        var secret = await EnrolledSecretAsync(factory, clock);
        using var browser = factory.CreateBrowser();
        (await LoginWithAsync(browser, Email, Password)).Dispose();

        for (var attempt = 1; attempt <= MaxFailedAttempts; attempt++)
        {
            using var wrong = await PostFromPageAsync(browser, ChallengePath, ChallengePath, ("Code", attempt == 2 ? "not a code" : "000000"));
            Assert.Contains(InvalidCode, await wrong.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
            Assert.False(ClearsCookie(wrong, ChallengeCookie));
        }

        using var locked = await PostFromPageAsync(browser, ChallengePath, ChallengePath, ("Code", FreshCode(secret, clock)));
        var page = await locked.Content.ReadAsStringAsync(Cancellation);
        using var login = await LoginWithAsync(browser, Email, Password);
        using var gone = await browser.GetAsync(ChallengePath, Cancellation);

        Assert.Contains(TooManyAttempts, page, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Code\"", page, StringComparison.Ordinal);
        Assert.False(SetsSession(locked));
        Assert.True(ClearsCookie(locked, ChallengeCookie));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains("Invalid email or password.", await login.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, gone.StatusCode);
        Assert.Equal(MaxFailedAttempts, await ValueAsync<int>(connectionString, "Users", "AccessFailedCount"));

        clock.Now += TimeSpan.FromMinutes(16);
        using var after = await LoginWithAsync(browser, Email, Password);
        Assert.Equal(ChallengePath, after.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task A_right_password_does_not_reset_the_count_of_wrong_codes_but_the_challenge_does()
    {
        var (factory, connectionString, clock) = await StartAsync();
        await using var host = factory;
        var secret = await EnrolledSecretAsync(factory, clock);

        for (var attempt = 0; attempt < MaxFailedAttempts - 1; attempt++)
        {
            using var browser = factory.CreateBrowser();
            (await LoginWithAsync(browser, Email, Password)).Dispose();
            using var wrong = await PostFromPageAsync(browser, ChallengePath, ChallengePath, ("Code", "000000"));
            Assert.Contains(InvalidCode, await wrong.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        }

        Assert.Equal(MaxFailedAttempts - 1, await ValueAsync<int>(connectionString, "Users", "AccessFailedCount"));

        using var last = factory.CreateBrowser();
        (await LoginWithAsync(last, Email, Password)).Dispose();
        using var passed = await PostFromPageAsync(last, ChallengePath, ChallengePath, ("Code", FreshCode(secret, clock)));

        Assert.True(SetsSession(passed));
        Assert.Equal(0, await ValueAsync<int>(connectionString, "Users", "AccessFailedCount"));
    }

    [Fact]
    public async Task A_wrong_password_still_counts_while_the_user_has_mfa()
    {
        var (factory, connectionString, clock) = await StartAsync();
        await using var host = factory;
        await EnrolledSecretAsync(factory, clock);
        using var browser = factory.CreateBrowser();

        using var wrong = await LoginWithAsync(browser, Email, "Wrong-Pass-1");

        Assert.Contains("Invalid email or password.", await wrong.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.False(SetsCookie(wrong, ChallengeCookie));
        Assert.Equal(1, await ValueAsync<int>(connectionString, "Users", "AccessFailedCount"));
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("recovery-codes")]
    public async Task Wrong_passwords_and_codes_on_the_security_forms_count_and_lock_while_the_session_stays(string form)
    {
        var (factory, connectionString, clock) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        var (secret, _) = await EnableAsync(browser, clock);
        var action = $"/account/security/{form}";

        var wrongPassword = await SubmitFormAsync(browser, action, "Wrong-Pass-1", FreshCode(secret, clock));
        var wrongCode = await SubmitFormAsync(browser, action, Password, "000000");
        var wrongRecovery = await SubmitFormAsync(browser, action, Password, "aaaa-bbbb-cccc-dddd");
        var locked = await SubmitFormAsync(browser, action, Password, FreshCode(secret, clock));

        Assert.Contains(InvalidPassword, wrongPassword, StringComparison.Ordinal);
        Assert.Contains(InvalidCode, wrongCode, StringComparison.Ordinal);
        Assert.Contains(InvalidCode, wrongRecovery, StringComparison.Ordinal);
        Assert.Contains(TooManyAttempts, locked, StringComparison.Ordinal);
        Assert.Equal(MaxFailedAttempts, await ValueAsync<int>(connectionString, "Users", "AccessFailedCount"));
        Assert.Equal(1, await CountSetAsync(connectionString, "TotpSecret"));

        using var stillSignedIn = await browser.GetAsync("/account/security", Cancellation);
        Assert.Equal(HttpStatusCode.OK, stillSignedIn.StatusCode);
        Assert.Contains("Two-factor authentication is on", await stillSignedIn.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Turning_mfa_on_or_off_ends_the_other_sessions_and_keeps_this_one()
    {
        var (factory, connectionString, clock) = await StartAsync();
        await using var host = factory;
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);
        using var ada = factory.CreateBrowser();
        (await RegisterAsync(ada, Email)).Dispose();
        using var other = factory.CreateBrowser();
        (await LoginWithAsync(other, Email, Password)).Dispose();
        Assert.True(await CanAuthorizeAsync(other));

        var (secret, codes) = await EnableAsync(ada, clock);

        Assert.False(await CanAuthorizeAsync(other));
        Assert.True(await CanAuthorizeAsync(ada));
        Assert.Equal(HttpStatusCode.OK, (await ada.GetAsync("/account/security", Cancellation)).StatusCode);

        using var third = await SignedInWithMfaAsync(factory, FreshCode(secret, clock));
        Assert.True(await CanAuthorizeAsync(third));

        var off = await SubmitFormAsync(ada, "/account/security/disable", Password, FreshCode(secret, clock));

        Assert.Contains("Two-factor authentication is off.", off, StringComparison.Ordinal);
        Assert.False(await CanAuthorizeAsync(third));
        Assert.True(await CanAuthorizeAsync(ada));
        Assert.Equal(0, await CountSetAsync(connectionString, "TotpSecret"));
        Assert.Equal(0, await CountSetAsync(connectionString, "LastTotpStep"));
        Assert.Equal(0, await CountAsync(connectionString, "UserRecoveryCodes"));

        using var plain = factory.CreateBrowser();
        using var signIn = await LoginWithAsync(plain, Email, Password);
        Assert.True(SetsSession(signIn));
        Assert.NotEmpty(codes);
    }

    [Fact]
    public async Task Disabling_with_a_recovery_code_consumes_it_and_turns_mfa_off()
    {
        var (factory, connectionString, clock) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        var (_, codes) = await EnableAsync(browser, clock);

        var page = await SubmitFormAsync(browser, "/account/security/disable", Password, codes[4]);

        Assert.Contains("Two-factor authentication is off.", page, StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(connectionString, "UserRecoveryCodes"));
        Assert.Equal(0, await CountSetAsync(connectionString, "TotpSecret"));
    }

    [Fact]
    public async Task New_recovery_codes_replace_the_old_ones_are_shown_once_and_leave_other_sessions_alone()
    {
        var (factory, connectionString, clock) = await StartAsync();
        await using var host = factory;
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        var (secret, oldCodes) = await EnableAsync(browser, clock);
        using var other = await SignedInWithMfaAsync(factory, FreshCode(secret, clock));
        var form = await browser.GetStringAsync("/account/security", Cancellation);

        using var response = await PostWithTokenOfAsync(
            browser, form, "/account/security/recovery-codes", ("Password", Password), ("Code", FreshCode(secret, clock)));
        var shown = await response.Content.ReadAsStringAsync(Cancellation);
        var newCodes = CodesIn(shown);
        var refreshed = await browser.GetStringAsync("/account/security", Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(10, newCodes.Count);
        Assert.Empty(newCodes.Intersect(oldCodes));
        Assert.Equal(10, await CountAsync(connectionString, "UserRecoveryCodes"));
        Assert.Equal(0, await CountAsync(connectionString, "UserRecoveryCodes", $"{database.Quote("CodeHash")} = '{Hash(oldCodes[0])}'"));
        Assert.Equal(1, await CountAsync(connectionString, "UserRecoveryCodes", $"{database.Quote("CodeHash")} = '{Hash(newCodes[0])}'"));
        Assert.DoesNotContain(newCodes[0], refreshed, StringComparison.Ordinal);
        Assert.Contains("You have 10 recovery codes left.", refreshed, StringComparison.Ordinal);
        Assert.True(await CanAuthorizeAsync(other));
        Assert.True(await CanAuthorizeAsync(browser));

        using var oldCode = await SignInWithAsync(factory, oldCodes[0]);
        using var newCode = await SignInWithAsync(factory, newCodes[0]);
        Assert.False(SetsSession(oldCode));
        Assert.True(SetsSession(newCode));
    }

    [Fact]
    public async Task The_security_page_warns_when_two_or_fewer_recovery_codes_are_left()
    {
        var (factory, _, clock) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        var (_, codes) = await EnableAsync(browser, clock);
        Assert.DoesNotContain("running out", await browser.GetStringAsync("/account/security", Cancellation), StringComparison.Ordinal);

        for (var used = 0; used < 7; used++)
        {
            await ConsumeRecoveryCodeAsync(factory, codes[used]);
        }

        Assert.DoesNotContain("running out", await browser.GetStringAsync("/account/security", Cancellation), StringComparison.Ordinal);

        await ConsumeRecoveryCodeAsync(factory, codes[7]);
        var warned = await browser.GetStringAsync("/account/security", Cancellation);

        Assert.Contains("You have 2 recovery codes left.", warned, StringComparison.Ordinal);
        Assert.Contains("running out", warned, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_that_ended_cannot_change_mfa()
    {
        var (factory, connectionString, clock) = await StartAsync();
        await using var host = factory;
        using var ada = factory.CreateBrowser();
        (await RegisterAsync(ada, Email)).Dispose();
        using var stale = factory.CreateBrowser();
        (await LoginWithAsync(stale, Email, Password)).Dispose();
        var staleEnable = await stale.GetStringAsync("/account/security/enable", Cancellation);
        var (secret, _) = await EnableAsync(ada, clock);

        using var page = await stale.GetAsync("/account/security", Cancellation);
        using var post = await PostWithTokenOfAsync(
            stale, staleEnable, "/account/security/enable", ("Ticket", HiddenValue(staleEnable, "Ticket")), ("Code", FreshCode(secret, clock)));

        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Contains("signInAgain=True", page.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.True(ClearsSession(page));
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        Assert.Equal(1, await CountSetAsync(connectionString, "TotpSecret"));
        Assert.Contains(SignInAgain, await stale.GetStringAsync("/account/login?signInAgain=True", Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_or_stale_challenge_sends_the_user_back_to_login()
    {
        var (factory, _, clock) = await StartAsync();
        await using var host = factory;
        await EnrolledSecretAsync(factory, clock);
        using var browser = factory.CreateBrowser();

        using var missing = await browser.GetAsync(ChallengePath, Cancellation);
        using var missingPost = await PostFromPageAsync(browser, "/account/login", ChallengePath, ("Code", "123456"));

        Assert.Equal(HttpStatusCode.Redirect, missing.StatusCode);
        Assert.Equal("/account/login?signInAgain=True", missing.Headers.Location!.OriginalString);
        Assert.Equal("/account/login?signInAgain=True", missingPost.Headers.Location!.OriginalString);
        Assert.Contains(SignInAgain, await browser.GetStringAsync("/account/login?signInAgain=True", Cancellation), StringComparison.Ordinal);

        // The stamp changes between the password and the code, here by an admin removing MFA.
        (await LoginWithAsync(browser, Email, Password)).Dispose();
        var admin = await AdminTokenAsync(browser);
        var id = await UserIdAsync(browser, admin);
        await WriteAsync(browser, HttpMethod.Delete, $"/api/v1/users/{id}/mfa", admin);

        using var stale = await PostFromPageAsync(browser, "/account/login", ChallengePath, ("Code", "123456"));

        Assert.Equal("/account/login?signInAgain=True", stale.Headers.Location!.OriginalString);
        Assert.True(ClearsCookie(stale, ChallengeCookie));
        Assert.False(SetsSession(stale));
    }

    [Fact]
    public async Task Email_confirmation_comes_before_the_challenge()
    {
        var connectionString = await database.CreateDatabaseAsync();
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var emails = new CapturingEmailSender();
        await using (var first = await StartOn(connectionString, clock, emails: null))
        {
            await EnrolledSecretAsync(first, clock);
        }

        await using var factory = await StartOn(connectionString, clock, emails);
        using var browser = factory.CreateBrowser();
        using var unconfirmed = await LoginWithAsync(browser, Email, Password);
        var admin = await AdminTokenAsync(browser);
        await WriteAsync(browser, HttpMethod.Post, $"/api/v1/users/{await UserIdAsync(browser, admin)}/send-confirmation", admin);
        var token = emails.LatestToken(Email, UserTokenPurpose.EmailConfirmation);
        (await PostFromPageAsync(browser, $"/account/confirm-email?token={token}", "/account/confirm-email", ("Token", token))).Dispose();
        using var confirmed = await LoginWithAsync(browser, Email, Password);

        Assert.Equal(HttpStatusCode.OK, unconfirmed.StatusCode);
        Assert.Contains("Confirm your email", await unconfirmed.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.False(SetsCookie(unconfirmed, ChallengeCookie));
        Assert.False(SetsSession(unconfirmed));
        Assert.Equal(ChallengePath, confirmed.Headers.Location!.OriginalString);
        Assert.True(SetsCookie(confirmed, ChallengeCookie));
    }

    [Theory]
    [InlineData("prompt", "login")]
    [InlineData("max_age", "30")]
    public async Task Prompt_login_and_max_age_ask_for_both_steps_again(string parameter, string value)
    {
        var (factory, _, clock) = await StartAsync();
        await using var host = factory;
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);
        var secret = await EnrolledSecretAsync(factory, clock);
        using var browser = await SignedInWithMfaAsync(factory, FreshCode(secret, clock));
        clock.Now += TimeSpan.FromMinutes(2);

        using var authorize = await browser.GetAsync(AuthorizePath(ClientId, "openid", NewPkce(), (parameter, value)), Cancellation);
        var returnUrl = QueryValue(authorize.Headers.Location, "ReturnUrl");
        using var password = await LoginAsync(browser, Email, returnUrl);
        using var passed = await PostFromPageAsync(browser, ChallengePath, ChallengePath, ("Code", FreshCode(secret, clock)));
        using var resumed = await browser.GetAsync(passed.Headers.Location!, Cancellation);

        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        Assert.Contains("/account/login", authorize.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.NotNull(returnUrl);
        Assert.Equal(ChallengePath, password.Headers.Location!.OriginalString);
        Assert.True(SetsSession(passed));
        Assert.Equal(HttpStatusCode.Redirect, resumed.StatusCode);
        Assert.NotNull(QueryValue(resumed.Headers.Location, "code"));
    }

    [Fact]
    public async Task The_id_token_carries_how_the_user_signed_in_and_nothing_else_does()
    {
        var (factory, _, clock) = await StartAsync();
        await using var host = factory;
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit, extraPermissions: Permissions.GrantTypes.RefreshToken);
        using var password = factory.CreateBrowser();
        (await RegisterAsync(password, Email)).Dispose();
        var passwordTokens = await SignInForTokensAsync(password, ClientId, "openid email offline_access");
        var (secret, codes) = await EnableAsync(password, clock);

        using var authenticator = await SignedInWithMfaAsync(factory, FreshCode(secret, clock));
        var authenticatorTokens = await SignInForTokensAsync(authenticator, ClientId, "openid email offline_access");
        using var recovery = await SignedInWithMfaAsync(factory, codes[0]);
        var recoveryTokens = await SignInForTokensAsync(recovery, ClientId, "openid email offline_access");

        Assert.Equal(["pwd"], Amr(passwordTokens, "id_token"));
        Assert.Equal(["pwd", "otp", "mfa"], Amr(authenticatorTokens, "id_token"));
        Assert.Equal(["pwd", "mfa"], Amr(recoveryTokens, "id_token"));

        foreach (var tokens in new[] { passwordTokens, authenticatorTokens, recoveryTokens })
        {
            Assert.False(Payload(tokens, "access_token").TryGetProperty("amr", out _));
            Assert.False(Payload(tokens, "access_token").TryGetProperty("auth_time", out _));
        }

        using var userInfo = await SendAsync(authenticator, HttpMethod.Get, "/connect/userinfo", authenticatorTokens.GetProperty("access_token").GetString()!);
        var claims = await ReadJsonAsync(userInfo);
        Assert.Equal(HttpStatusCode.OK, userInfo.StatusCode);
        Assert.False(claims.TryGetProperty("amr", out _));

        // Both kinds of exchange keep it, as they keep auth_time.
        using var refreshed = await PostRefreshAsync(authenticator, ClientId, authenticatorTokens.GetProperty("refresh_token").GetString()!);
        var refreshedTokens = await ReadJsonAsync(refreshed);
        using var refreshedAgain = await PostRefreshAsync(authenticator, ClientId, refreshedTokens.GetProperty("refresh_token").GetString()!);
        var refreshedAgainTokens = await ReadJsonAsync(refreshedAgain);
        using var passwordRefreshed = await PostRefreshAsync(password, ClientId, passwordTokens.GetProperty("refresh_token").GetString()!);

        Assert.Equal(["pwd", "otp", "mfa"], Amr(refreshedTokens, "id_token"));
        Assert.Equal(["pwd", "otp", "mfa"], Amr(refreshedAgainTokens, "id_token"));
        Assert.Equal(["pwd"], Amr(await ReadJsonAsync(passwordRefreshed), "id_token"));
        Assert.False(Payload(refreshedTokens, "access_token").TryGetProperty("amr", out _));
        Assert.Equal(
            Payload(authenticatorTokens, "id_token").GetProperty("auth_time").GetInt64(),
            Payload(refreshedTokens, "id_token").GetProperty("auth_time").GetInt64());
    }

    [Fact]
    public async Task The_session_that_turned_mfa_on_keeps_the_amr_it_signed_in_with()
    {
        var (factory, _, clock) = await StartAsync();
        await using var host = factory;
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        var (secret, _) = await EnableAsync(browser, clock);

        // The session was re-signed with the new stamp, and it did not prove a second factor by turning one on.
        var tokens = await SignInForTokensAsync(browser, ClientId, "openid");

        Assert.Equal(["pwd"], Amr(tokens, "id_token"));
        Assert.NotEmpty(secret);
    }

    [Fact]
    public async Task The_admin_can_remove_mfa_and_the_user_signs_in_with_the_password_alone()
    {
        var (factory, connectionString, clock) = await StartAsync();
        await using var host = factory;
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await EnableAsync(browser, clock);
        var admin = await AdminTokenAsync(browser);
        var id = await UserIdAsync(browser, admin);

        using var reset = await SendAsync(browser, HttpMethod.Delete, $"/api/v1/users/{id}/mfa", admin);
        var user = await GetJsonAsync(browser, admin, $"/api/v1/users/{id}");
        var stamp = await ValueAsync<string>(connectionString, "Users", "SecurityStamp");
        using var again = await SendAsync(browser, HttpMethod.Delete, $"/api/v1/users/{id}/mfa", admin);
        using var unknown = await SendAsync(browser, HttpMethod.Delete, $"/api/v1/users/{Guid.NewGuid()}/mfa", admin);
        using var plain = factory.CreateBrowser();
        using var signIn = await LoginWithAsync(plain, Email, Password);

        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.False(user.GetProperty("mfaEnabled").GetBoolean());
        Assert.Equal(0, await CountSetAsync(connectionString, "TotpSecret"));
        Assert.Equal(0, await CountAsync(connectionString, "UserRecoveryCodes"));
        Assert.False(await CanAuthorizeAsync(browser));
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Equal(stamp, await ValueAsync<string>(connectionString, "Users", "SecurityStamp"));
        await AssertProblemAsync(unknown, HttpStatusCode.NotFound, "user.not_found", field: null);
        Assert.True(SetsSession(signIn));
    }

    [Fact]
    public async Task Resetting_mfa_that_is_off_answers_204_and_keeps_the_sessions()
    {
        var (factory, _, _) = await StartAsync();
        await using var host = factory;
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        var admin = await AdminTokenAsync(browser);

        using var reset = await SendAsync(browser, HttpMethod.Delete, $"/api/v1/users/{await UserIdAsync(browser, admin)}/mfa", admin);

        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.True(await CanAuthorizeAsync(browser));
    }

    [Fact]
    public async Task A_password_set_deactivating_and_activating_leave_mfa_alone()
    {
        var (factory, connectionString, clock) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        var (secret, _) = await EnableAsync(browser, clock);
        var admin = await AdminTokenAsync(browser);
        var id = await UserIdAsync(browser, admin);

        await WriteAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/password", admin, new { password = "Sharp-Id-2027" });
        await WriteAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/deactivate", admin);
        await WriteAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/activate", admin);
        var user = await GetJsonAsync(browser, admin, $"/api/v1/users/{id}");
        using var signIn = await LoginWithAsync(browser, Email, "Sharp-Id-2027");

        Assert.True(user.GetProperty("mfaEnabled").GetBoolean());
        Assert.Equal(10, await CountAsync(connectionString, "UserRecoveryCodes"));
        Assert.Equal(ChallengePath, signIn.Headers.Location!.OriginalString);
        Assert.NotEmpty(secret);
    }

    [Fact]
    public async Task A_conflict_on_disabling_leaves_the_recovery_code_unspent_and_a_retry_leaves_no_row_behind()
    {
        InterferingUnitOfWork.Interference? interference = null;
        var (factory, connectionString, clock) = await StartAsync(services => interference = InterferingUnitOfWork.Replace(services));
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        var (_, codes) = await EnableAsync(browser, clock);
        var stamp = await ValueAsync<string>(connectionString, "Users", "SecurityStamp");

        interference!.Next = ChangeProfileElsewhereAsync;
        using var conflicted = await PostFromPageAsync(browser, "/account/security", "/account/security/disable", ("Password", Password), ("Code", codes[0]));
        var conflict = await conflicted.Content.ReadAsStringAsync(Cancellation);

        Assert.Equal(HttpStatusCode.OK, conflicted.StatusCode);
        Assert.Contains("The account changed while saving. Try again.", conflict, StringComparison.Ordinal);
        Assert.Equal(1, interference.Conflicts);
        Assert.Equal(1, await CountSetAsync(connectionString, "TotpSecret"));
        Assert.Equal(10, await CountAsync(connectionString, "UserRecoveryCodes"));
        Assert.Equal(1, await CountAsync(connectionString, "UserRecoveryCodes", $"{database.Quote("CodeHash")} = '{Hash(codes[0])}'"));
        Assert.Equal(stamp, await ValueAsync<string>(connectionString, "Users", "SecurityStamp"));
        Assert.Equal(0, await ValueAsync<int>(connectionString, "Users", "AccessFailedCount"));

        var retried = await SubmitFormAsync(browser, "/account/security/disable", Password, codes[0]);

        Assert.Contains("Two-factor authentication is off.", retried, StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(connectionString, "UserRecoveryCodes"));
        Assert.Equal(0, await CountSetAsync(connectionString, "TotpSecret"));
    }

    [Fact]
    public async Task A_conflict_on_new_recovery_codes_leaves_the_authenticator_code_unspent_and_the_old_codes_in_place()
    {
        InterferingUnitOfWork.Interference? interference = null;
        var (factory, connectionString, clock) = await StartAsync(services => interference = InterferingUnitOfWork.Replace(services));
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        var (secret, oldCodes) = await EnableAsync(browser, clock);
        var step = await ValueAsync<long>(connectionString, "Users", "LastTotpStep");
        var code = FreshCode(secret, clock);

        interference!.Next = ChangeProfileElsewhereAsync;
        var conflict = await SubmitFormAsync(browser, "/account/security/recovery-codes", Password, code);

        Assert.Contains("The account changed while saving. Try again.", conflict, StringComparison.Ordinal);
        Assert.Equal(1, interference.Conflicts);
        Assert.Empty(CodesIn(conflict));
        Assert.Equal(step, await ValueAsync<long>(connectionString, "Users", "LastTotpStep"));
        Assert.Equal(10, await CountAsync(connectionString, "UserRecoveryCodes"));

        foreach (var old in oldCodes)
        {
            Assert.Equal(1, await CountAsync(connectionString, "UserRecoveryCodes", $"{database.Quote("CodeHash")} = '{Hash(old)}'"));
        }

        using var retried = await PostFromPageAsync(
            browser, "/account/security", "/account/security/recovery-codes", ("Password", Password), ("Code", code));

        Assert.Equal(10, CodesIn(await retried.Content.ReadAsStringAsync(Cancellation)).Count);
        Assert.Equal(10, await CountAsync(connectionString, "UserRecoveryCodes"));
        Assert.Equal(0, await CountAsync(connectionString, "UserRecoveryCodes", $"{database.Quote("CodeHash")} = '{Hash(oldCodes[0])}'"));
    }

    [Fact]
    public async Task A_stale_challenge_during_an_authorize_flow_keeps_the_return_url()
    {
        var (factory, _, clock) = await StartAsync();
        await using var host = factory;
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);
        await EnrolledSecretAsync(factory, clock);
        using var browser = factory.CreateBrowser();
        using var authorize = await browser.GetAsync(AuthorizePath(ClientId, "openid", NewPkce()), Cancellation);
        var returnUrl = QueryValue(authorize.Headers.Location, "ReturnUrl");
        using var password = await LoginAsync(browser, Email, returnUrl);
        var admin = await AdminTokenAsync(browser);
        await WriteAsync(browser, HttpMethod.Delete, $"/api/v1/users/{await UserIdAsync(browser, admin)}/mfa", admin);

        using var stale = await PostFromPageAsync(browser, "/account/login", ChallengePath, ("Code", "123456"));
        var login = await browser.GetStringAsync(stale.Headers.Location!, Cancellation);

        Assert.NotNull(returnUrl);
        Assert.Equal(ChallengePath, password.Headers.Location!.OriginalString);
        Assert.Equal("True", Query(stale.Headers.Location, "signInAgain"));
        Assert.Equal(returnUrl, Query(stale.Headers.Location, "returnUrl"));
        Assert.Equal(returnUrl, HiddenValue(login, "ReturnUrl"));
        Assert.Contains(SignInAgain, login, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_challenge_older_than_five_minutes_sends_the_user_back_to_login()
    {
        var (factory, _, clock) = await StartAsync();
        await using var host = factory;
        await EnrolledSecretAsync(factory, clock);
        using var browser = factory.CreateBrowser();
        (await LoginWithAsync(browser, Email, Password)).Dispose();

        clock.Now += TimeSpan.FromMinutes(4);
        using var within = await browser.GetAsync(ChallengePath, Cancellation);
        clock.Now += TimeSpan.FromMinutes(2);
        using var expired = await browser.GetAsync(ChallengePath, Cancellation);
        using var expiredPost = await PostFromPageAsync(browser, "/account/login", ChallengePath, ("Code", "123456"));

        Assert.Equal(HttpStatusCode.OK, within.StatusCode);
        Assert.Equal("/account/login?signInAgain=True", expired.Headers.Location!.OriginalString);
        Assert.Equal("/account/login?signInAgain=True", expiredPost.Headers.Location!.OriginalString);
        Assert.False(SetsSession(expiredPost));
    }

    [Fact]
    public async Task An_altered_challenge_cookie_is_rejected()
    {
        var (factory, _, clock) = await StartAsync();
        await using var host = factory;
        await EnrolledSecretAsync(factory, clock);
        using var browser = factory.CreateBrowser();
        using var password = await LoginWithAsync(browser, Email, Password);
        var value = password.Headers.GetValues("Set-Cookie").Single(cookie => cookie.StartsWith(ChallengeCookie + "=", StringComparison.Ordinal))
            .Split(';')[0][(ChallengeCookie.Length + 1)..];
        var altered = value[..^1] + (value[^1] == 'A' ? 'B' : 'A');

        // A client that keeps no cookies of its own, so the test chooses what it sends.
        using var raw = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        using var loginPage = await raw.GetAsync("/account/login", Cancellation);
        var antiforgery = loginPage.Headers.GetValues("Set-Cookie").Single(cookie => cookie.StartsWith("__Host-sharpid-antiforgery=", StringComparison.Ordinal)).Split(';')[0];
        var token = WebUtility.HtmlDecode(AntiforgeryToken().Match(await loginPage.Content.ReadAsStringAsync(Cancellation)).Groups[1].Value);

        using var intact = await SendWithCookiesAsync(raw, HttpMethod.Get, $"{ChallengeCookie}={value}", form: null);
        using var getAltered = await SendWithCookiesAsync(raw, HttpMethod.Get, $"{ChallengeCookie}={altered}", form: null);
        using var postAltered = await SendWithCookiesAsync(
            raw, HttpMethod.Post, $"{antiforgery}; {ChallengeCookie}={altered}", [("Code", "123456"), ("__RequestVerificationToken", token)]);

        Assert.Equal(HttpStatusCode.OK, intact.StatusCode);
        Assert.Equal("/account/login?signInAgain=True", getAltered.Headers.Location!.OriginalString);
        Assert.Equal("/account/login?signInAgain=True", postAltered.Headers.Location!.OriginalString);
        Assert.False(SetsSession(postAltered));
    }

    [Fact]
    public async Task Resetting_mfa_through_the_admin_api_is_logged_with_the_caller_and_the_target()
    {
        var (factory, connectionString, _) = await StartAsync(("Logging:Database:Enabled", "true"));
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        var admin = await AdminTokenAsync(browser);
        var id = await UserIdAsync(browser, admin);

        await WriteAsync(browser, HttpMethod.Delete, $"/api/v1/users/{id}/mfa", admin);

        Assert.True(await WaitForLogAsync(
            connectionString,
            $"{database.Quote("Message")} LIKE '%sharpid-admin%Users.ResetMfa%{id}%'"));
    }

    private static async Task<HttpResponseMessage> SendWithCookiesAsync(
        HttpClient client, HttpMethod method, string cookies, (string Name, string Value)[]? form)
    {
        using var request = new HttpRequestMessage(method, ChallengePath);
        request.Headers.Add("Cookie", cookies);

        if (form is not null)
        {
            request.Content = new FormUrlEncodedContent(form.Select(field => KeyValuePair.Create(field.Name, field.Value)));
        }

        return await client.SendAsync(request, Cancellation);
    }

    private static async Task<HttpResponseMessage[]> ChallengeInParallelAsync(SharpIdFactory factory, IReadOnlyList<string> codes)
    {
        var browsers = new List<HttpClient>();

        try
        {
            foreach (var _ in codes)
            {
                var browser = factory.CreateBrowser();
                browsers.Add(browser);
                (await LoginWithAsync(browser, Email, Password)).Dispose();
            }

            var pages = await Task.WhenAll(browsers.Select(browser => browser.GetStringAsync(ChallengePath, Cancellation)));

            return await Task.WhenAll(browsers.Select((browser, index) => PostWithTokenOfAsync(browser, pages[index], ChallengePath, ("Code", codes[index]))));
        }
        finally
        {
            browsers.ForEach(browser => browser.Dispose());
        }
    }

    private static async Task AssertOthersInvalidAsync(IEnumerable<HttpResponseMessage> responses)
    {
        foreach (var response in responses.Where(response => !SetsSession(response)))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains(InvalidCode, await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        }
    }

    private static async Task<string> SubmitFormAsync(HttpClient browser, string action, string password, string code)
    {
        using var response = await PostFromPageAsync(browser, "/account/security", action, ("Password", password), ("Code", code));

        return await response.Content.ReadAsStringAsync(Cancellation);
    }

    /// <summary>Signs in on a new browser through the challenge and returns the response of the code.</summary>
    private static async Task<HttpResponseMessage> SignInWithAsync(SharpIdFactory factory, string code)
    {
        using var browser = factory.CreateBrowser();
        using var password = await LoginWithAsync(browser, Email, Password);
        Assert.Equal(ChallengePath, password.Headers.Location!.OriginalString);

        return await PostFromPageAsync(browser, ChallengePath, ChallengePath, ("Code", code));
    }

    private static async Task<HttpClient> SignedInWithMfaAsync(SharpIdFactory factory, string code)
    {
        var browser = factory.CreateBrowser();
        (await LoginWithAsync(browser, Email, Password)).Dispose();
        using var passed = await PostFromPageAsync(browser, ChallengePath, ChallengePath, ("Code", code));
        Assert.True(SetsSession(passed));

        return browser;
    }

    /// <summary>Registers the user in a browser of its own, turns MFA on and returns the secret.</summary>
    private static async Task<string> EnrolledSecretAsync(SharpIdFactory factory, ManualTimeProvider clock) =>
        (await EnrolledAsync(factory, clock)).Secret;

    private static async Task<(string Secret, IReadOnlyList<string> Codes)> EnrolledAsync(SharpIdFactory factory, ManualTimeProvider clock)
    {
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();

        return await EnableAsync(browser, clock);
    }

    /// <summary>Runs the enrollment pages in a signed-in browser.</summary>
    private static async Task<(string Secret, IReadOnlyList<string> Codes)> EnableAsync(HttpClient browser, ManualTimeProvider clock)
    {
        var page = await browser.GetStringAsync("/account/security/enable", Cancellation);
        var secret = SecretIn(page);
        using var response = await PostWithTokenOfAsync(
            browser, page, "/account/security/enable", ("Ticket", HiddenValue(page, "Ticket")), ("Code", TotpCode(secret, clock.Now)));
        var codes = CodesIn(await response.Content.ReadAsStringAsync(Cancellation));

        Assert.Equal(10, codes.Count);

        return (secret, codes);
    }

    private static async Task ConsumeRecoveryCodeAsync(SharpIdFactory factory, string code)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var user = await UserWithCodesAsync(scope.ServiceProvider);
        Assert.True(user.ConsumeRecoveryCode(Hash(code)));
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
    }

    // The login redirect is relative, which the shared helper cannot read.
    private static string? Query(Uri? location, string name) =>
        QueryValue(location is { IsAbsoluteUri: false } ? new Uri(new Uri("https://localhost"), location) : location, name);

    private static async Task<User> UserWithCodesAsync(IServiceProvider services)
    {
        var users = services.GetRequiredService<IUserRepository>();
        var id = (await users.FindByEmailAsync(Email, Cancellation))!.Id;

        return (await users.FindWithRecoveryCodesAsync(id, Cancellation))!;
    }

    // Changes the user's row from another scope, as any concurrent write would, so the save that follows conflicts.
    private static async Task ChangeProfileElsewhereAsync(IServiceProvider services)
    {
        var user = (await services.GetRequiredService<IUserRepository>().FindByEmailAsync(Email, Cancellation))!;
        user.UpdateProfile("Ada", null, null);
        await services.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
    }

    private async Task<bool> WaitForLogAsync(string connectionString, string filter)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(30);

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

    private static async Task<bool> CanAuthorizeAsync(HttpClient browser)
    {
        using var response = await browser.GetAsync(AuthorizePath(ClientId, "openid", NewPkce()), Cancellation);

        return response.StatusCode == HttpStatusCode.Redirect && QueryValue(response.Headers.Location, "code") is not null;
    }

    private static async Task<string> UserIdAsync(HttpClient client, string admin) =>
        (await GetJsonAsync(client, admin, $"/api/v1/users?email={Email}")).GetProperty("items")[0].GetProperty("id").GetString()!;

    private static string[] Amr(JsonElement tokens, string name) =>
        [.. Payload(tokens, name).GetProperty("amr").EnumerateArray().Select(value => value.GetString()!)];

    private static JsonElement Payload(JsonElement tokens, string name) =>
        JsonDocument.Parse(Base64UrlEncoder.Decode(new JsonWebToken(tokens.GetProperty(name).GetString()!).EncodedPayload)).RootElement.Clone();

    private static string Hash(string code) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(code.Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant())));

    private static string SecretIn(string html) =>
        SecretCode().Match(html) is { Success: true } match
            ? match.Groups[1].Value.Replace(" ", string.Empty, StringComparison.Ordinal)
            : throw new InvalidOperationException("The page shows no secret.");

    private static List<string> CodesIn(string html) =>
        [.. RecoveryCode().Matches(html).Select(match => match.Groups[1].Value)];

    /// <summary>A code for the step after the last one the test used, moving the clock there.</summary>
    private static string FreshCode(string secret, ManualTimeProvider clock)
    {
        clock.Now += TimeSpan.FromSeconds(StepSeconds);

        return TotpCode(secret, clock.Now);
    }

    /// <summary>RFC 6238 with SHA-1 and 6 digits, written again here so the server is checked against a second implementation.</summary>
    private static string TotpCode(string secret, DateTimeOffset time)
    {
        var key = DecodeBase32(secret);
        var counter = BitConverter.GetBytes(time.ToUnixTimeSeconds() / StepSeconds);

        if (BitConverter.IsLittleEndian)
        {
            Array.Reverse(counter);
        }

        var hash = HMACSHA1.HashData(key, counter);
        var offset = hash[^1] & 0xF;
        var binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];

        return (binary % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    private static byte[] DecodeBase32(string text)
    {
        const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>();
        var buffer = 0;
        var bits = 0;

        foreach (var character in text)
        {
            buffer = (buffer << 5) | Alphabet.IndexOf(character, StringComparison.Ordinal);
            bits += 5;

            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)(buffer >> bits));
                buffer &= (1 << bits) - 1;
            }
        }

        return [.. bytes];
    }

    private static bool SetsCookie(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies)
        && cookies.Any(value => value.StartsWith(name + "=", StringComparison.Ordinal) && !value.StartsWith(name + "=;", StringComparison.Ordinal));

    private static bool ClearsCookie(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies)
        && cookies.Any(value => value.StartsWith(name + "=;", StringComparison.Ordinal)
            && value.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));

    private async Task<long> CountAsync(string connectionString, string table, string? where = null) =>
        await database.ScalarAsync<long>(
            connectionString,
            $"SELECT COUNT(*) FROM {database.Quote(table)}" + (where is null ? string.Empty : " WHERE " + where));

    /// <summary>How many users have a value in the column.</summary>
    private Task<long> CountSetAsync(string connectionString, string column) =>
        CountAsync(connectionString, "Users", $"{database.Quote(column)} IS NOT NULL");

    private Task<T?> ValueAsync<T>(string connectionString, string table, string column) =>
        database.ScalarAsync<T>(connectionString, $"SELECT {database.Quote(column)} FROM {database.Quote(table)}");

    private Task<(SharpIdFactory Factory, string ConnectionString, ManualTimeProvider Clock)> StartAsync(params (string Key, string Value)[] settings) =>
        StartAsync(configureServices: null, settings);

    private async Task<(SharpIdFactory Factory, string ConnectionString, ManualTimeProvider Clock)> StartAsync(
        Action<IServiceCollection>? configureServices, params (string Key, string Value)[] settings)
    {
        var connectionString = await database.CreateDatabaseAsync();
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var factory = await StartAdminAsync(
            database,
            connectionString,
            settings: [("Lockout:MaxFailedAttempts", MaxFailedAttempts.ToString(CultureInfo.InvariantCulture)), .. settings],
            configureServices: services =>
            {
                services.AddSingleton<TimeProvider>(clock);
                configureServices?.Invoke(services);
            });

        return (factory, connectionString, clock);
    }

    private async Task<SharpIdFactory> StartOn(string connectionString, ManualTimeProvider clock, CapturingEmailSender? emails) =>
        await StartAdminAsync(
            database,
            connectionString,
            settings: emails is null ? [] : CapturingEmailSender.Settings(requireConfirmation: true),
            configureServices: services =>
            {
                services.AddSingleton<TimeProvider>(clock);
                emails?.Register(services);
            });

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();

    [GeneratedRegex("<code class=\"secret\">([A-Z2-7 ]+)</code>")]
    private static partial Regex SecretCode();

    [GeneratedRegex("<code>([a-z2-7]{4}(?:-[a-z2-7]{4}){3})</code>")]
    private static partial Regex RecoveryCode();
}

public sealed class PostgreSqlMfaTests(PostgreSqlFixture database)
    : MfaTests(database);

public sealed class SqlServerMfaTests(SqlServerFixture database)
    : MfaTests(database);
