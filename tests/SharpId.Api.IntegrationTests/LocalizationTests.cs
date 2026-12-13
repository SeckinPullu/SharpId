using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Application.Abstractions.Security;
using SharpId.Domain.Entities;
using static SharpId.Api.IntegrationTests.Infrastructure.AdminApiClient;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;

namespace SharpId.Api.IntegrationTests;

/// <summary>Pages are written the same on every provider, so one database provider is enough.</summary>
public sealed class LocalizationTests(PostgreSqlFixture database)
{
    private const string Email = "ada@example.com";
    private const string ClientId = "web";
    private const string AuthenticatorCode = "123456";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static TheoryData<string?> Languages => new(null, "tr-TR,tr;q=0.9,en;q=0.5");

    [Theory]
    [MemberData(nameof(Languages))]
    public async Task Every_page_is_written_in_the_browsers_language(string? acceptLanguage)
    {
        var turkish = acceptLanguage is not null;
        var emails = new CapturingEmailSender();
        await using var factory = await StartAsync(emails, CapturingEmailSender.Settings(requireConfirmation: true));
        using var browser = Browser(factory, acceptLanguage);
        await CreateClientAsync(factory.Services, ClientId);
        var page = new PageCheck(turkish);

        await page.GetAsync(browser, "/account/login", "Sign in to SharpId", "Giriş yapın · SharpId");
        await page.GetAsync(browser, "/account/register", "Create an account", "Hesap oluşturun");
        await page.GetAsync(browser, "/account/forgot-password", "Forgot your password?", "Parolanızı mı unuttunuz?");
        await page.GetAsync(browser, "/account/reset-password?token=abc", "Choose a new password", "Yeni bir parola belirleyin");
        await page.GetAsync(browser, "/account/confirm-email?token=abc", "Confirm my email", "E-posta adresimi doğrula");

        var checkEmail = await page.ReadAsync(await RegisterAsync(browser, Email), "Check your email", "E-postanızı kontrol edin");
        await page.ReadAsync(
            await PostWithTokenOfAsync(browser, checkEmail, "/account/resend-confirmation", ("Ticket", HiddenValue(checkEmail, "Ticket"))),
            "a new link is on its way",
            "yeni bir bağlantı gönderiliyor");
        await page.ReadAsync(
            await LoginWithAsync(browser, Email, Password),
            "Confirm your email address before you sign in to SharpId.",
            "SharpId hesabınızla giriş yapmadan önce e-posta adresinizi doğrulayın.");
        await page.ReadAsync(
            await PostFromPageAsync(browser, "/account/forgot-password", "/account/forgot-password", ("Email", Email)),
            "If an account uses that email",
            "Bu e-posta adresini kullanan bir hesap varsa");

        var token = emails.LatestToken(Email, UserTokenPurpose.EmailConfirmation);
        await page.ReadAsync(
            await PostFromPageAsync(browser, "/account/confirm-email?token=" + Uri.EscapeDataString(token), "/account/confirm-email", ("Token", token)),
            "Your email is confirmed",
            "E-posta adresiniz doğrulandı");

        using (var signedIn = await LoginWithAsync(browser, Email, Password))
        {
            Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        }

        await page.GetAsync(browser, "/", "You are signed in", "Oturum açtınız");
        await page.GetAsync(browser, "/account/security", "Two-factor authentication is off", "İki adımlı doğrulama kapalı");
        var enable = await page.GetAsync(browser, "/account/security/enable", "Scan this QR code", "Bu QR kodunu");
        await page.ReadAsync(
            await PostWithTokenOfAsync(browser, enable, "/account/security/enable", ("Ticket", HiddenValue(enable, "Ticket")), ("Code", AuthenticatorCode)),
            "Save these recovery codes somewhere safe.",
            "Bu kurtarma kodlarını güvenli bir yerde saklayın.");
        await page.GetAsync(browser, "/account/security", "You have 10 recovery codes left.", "10 kurtarma kodunuz kaldı.");

        var consent = await page.GetAsync(
            browser,
            AuthorizePath(ClientId, "openid email", NewPkce()),
            "Allow Test App to sign you in with SharpId?",
            "SharpId hesabınızla Test App uygulamasında oturum açılmasına izin veriyor musunuz?");
        Assert.Contains(turkish ? "E-posta adresiniz" : "Your email address", consent, StringComparison.Ordinal);
        await page.GetAsync(
            browser,
            $"/connect/endsession?client_id={ClientId}&post_logout_redirect_uri={Uri.EscapeDataString(PostLogoutRedirectUri)}",
            "Sign out of SharpId?",
            "SharpId oturumunu kapatmak istiyor musunuz?");

        using var challenge = factory.CreateBrowser();
        SetLanguage(challenge, acceptLanguage);
        (await LoginWithAsync(challenge, Email, Password)).Dispose();
        await page.GetAsync(challenge, "/account/login/mfa", "Enter the 6-digit code", "6 haneli kodu");
        await page.ReadAsync(
            await PostFromPageAsync(challenge, "/account/login/mfa", "/account/login/mfa", ("Code", "000000")),
            "Invalid code.",
            "Kod geçersiz.");
    }

    [Fact]
    public async Task Form_errors_are_written_in_turkish_with_their_values()
    {
        await using var factory = await StartAsync(emails: null, []);
        using var browser = Browser(factory, "tr");
        var page = new PageCheck(turkish: true);

        var registration = await page.ReadAsync(
            await PostFromPageAsync(browser, "/account/register", "/account/register", ("Email", "not-an-email"), ("Password", "Ab1!"), ("ConfirmPassword", "other")),
            "Geçerli bir e-posta adresi girin.",
            "Geçerli bir e-posta adresi girin.");
        Assert.Contains("Parola 8 ile 128 karakter arasında olmalıdır.", registration, StringComparison.Ordinal);
        Assert.Contains("Parolalar eşleşmiyor.", registration, StringComparison.Ordinal);
        Assert.DoesNotContain("Password must", registration, StringComparison.Ordinal);

        var weak = await page.ReadAsync(
            await PostFromPageAsync(browser, "/account/register", "/account/register", ("Email", Email), ("Password", "abcdefgh"), ("ConfirmPassword", "abcdefgh")),
            "Parola bir büyük harf içermelidir.",
            "Parola bir büyük harf içermelidir.");
        Assert.DoesNotContain("Password must", weak, StringComparison.Ordinal);

        await page.ReadAsync(
            await LoginWithAsync(browser, "nobody@example.com", Password),
            "E-posta adresi ya da parola hatalı.",
            "E-posta adresi ya da parola hatalı.");
        await page.ReadAsync(
            await PostFromPageAsync(browser, "/account/login", "/account/login", ("Email", ""), ("Password", "")),
            "Bir e-posta adresi girin.",
            "Bir e-posta adresi girin.");
        await page.ReadAsync(
            await PostFromPageAsync(browser, "/account/login", "/account/login", ("Email", Email), ("Password", new string('A', 129))),
            "E-posta adresi ya da parola hatalı.",
            "E-posta adresi ya da parola hatalı.");
    }

    [Fact]
    public async Task A_browser_matching_no_supported_language_gets_the_default_culture()
    {
        await using var factory = await StartAsync(emails: null, [("Localization:DefaultCulture", "tr")]);
        using var browser = Browser(factory, "de-DE,de;q=0.9");

        await new PageCheck(turkish: true).GetAsync(browser, "/account/login", "Sign in to SharpId", "Giriş yapın · SharpId");
    }

    [Fact]
    public async Task Static_files_and_json_helpers_carry_no_language_headers()
    {
        await using var factory = await StartAsync(emails: null, []);
        using var browser = Browser(factory, "tr");

        using var css = await browser.GetAsync("/css/site.css", Cancellation);

        Assert.Equal(HttpStatusCode.OK, css.StatusCode);
        Assert.Empty(css.Content.Headers.ContentLanguage);
        Assert.DoesNotContain("Accept-Language", css.Headers.Vary);
    }

    [Fact]
    public async Task The_admin_api_stays_english_in_any_language()
    {
        var emails = new CapturingEmailSender();
        await using var factory = await StartAsync(emails, [.. CapturingEmailSender.Settings(), ("Localization:DefaultCulture", "tr")]);
        using var client = Browser(factory, "tr-TR,tr;q=0.9");
        var admin = await AdminTokenAsync(client);

        using var badPage = await SendAsync(client, HttpMethod.Get, "/api/v1/users?limit=abc", admin);
        var badPageBody = await badPage.Content.ReadAsStringAsync(Cancellation);
        using var badUser = await SendAsync(client, HttpMethod.Post, "/api/v1/users", admin, new { email = "not-an-email", password = "weak" });
        var badUserBody = await badUser.Content.ReadAsStringAsync(Cancellation);

        Assert.Equal(HttpStatusCode.BadRequest, badPage.StatusCode);
        Assert.Equal(new DefaultModelBindingMessageProvider().NonPropertyAttemptedValueIsInvalidAccessor("abc"), Message(badPageBody));
        Assert.Equal("The value 'abc' is not valid.", Message(badPageBody));
        Assert.Equal(HttpStatusCode.BadRequest, badUser.StatusCode);
        Assert.Contains("Enter a valid email address.", Message(badUserBody), StringComparison.Ordinal);
        Assert.Contains("Password must be 8 to 128 characters long.", Message(badUserBody), StringComparison.Ordinal);
        Assert.Empty(badUser.Content.Headers.ContentLanguage);

        // The Admin API runs in the default culture, whatever language its caller sends.
        using var englishCaller = Browser(factory, "en-US,en;q=0.9");
        var user = await WriteAsync(englishCaller, HttpMethod.Post, "/api/v1/users", admin, new { email = Email });
        await WriteAsync(englishCaller, HttpMethod.Post, $"/api/v1/users/{user.GetProperty("id").GetString()}/send-password-reset", admin);

        Assert.Equal("tr", Assert.Single(emails.Sent).Culture);
    }

    [Fact]
    public async Task An_email_asked_for_in_the_ui_is_written_in_its_language()
    {
        var emails = new CapturingEmailSender();
        await using var factory = await StartAsync(emails, CapturingEmailSender.Settings());
        using var turkish = Browser(factory, "tr-TR,tr;q=0.9");
        using var english = Browser(factory, null);

        (await RegisterAsync(turkish, Email)).Dispose();
        (await RegisterAsync(english, "grace@example.com")).Dispose();

        Assert.Equal("tr", emails.Sent.Single(email => email.To == Email).Culture);
        Assert.Equal("en", emails.Sent.Single(email => email.To == "grace@example.com").Culture);
    }

    [Fact]
    public async Task Model_binding_messages_of_the_ui_are_localized()
    {
        await using var factory = await StartAsync(emails: null, []);
        var messages = factory.Services.GetRequiredService<IOptions<MvcOptions>>().Value.ModelBindingMessageProvider;
        var original = CultureInfo.CurrentUICulture;

        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");
            Assert.Equal("'abc' değeri Limit için geçerli değil.", messages.AttemptedValueIsInvalidAccessor("abc", "Limit"));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            Assert.Equal("The value 'abc' is not valid for Limit.", messages.AttemptedValueIsInvalidAccessor("abc", "Limit"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    private async Task<SharpIdFactory> StartAsync(CapturingEmailSender? emails, (string Key, string Value)[] settings) =>
        await StartAdminAsync(
            database,
            await database.CreateDatabaseAsync(),
            settings: settings,
            configureServices: services =>
            {
                services.AddSingleton<ITotpService, AcceptingTotpService>();
                emails?.Register(services);
            });

    private static HttpClient Browser(SharpIdFactory factory, string? acceptLanguage)
    {
        var browser = factory.CreateBrowser();
        SetLanguage(browser, acceptLanguage);

        return browser;
    }

    private static void SetLanguage(HttpClient browser, string? acceptLanguage)
    {
        if (acceptLanguage is not null)
        {
            browser.DefaultRequestHeaders.Add("Accept-Language", acceptLanguage);
        }
    }

    private static string Message(string problem) =>
        string.Join(" ", JsonDocument.Parse(problem).RootElement.GetProperty("errors").EnumerateArray().Select(error => error.GetProperty("message").GetString()));

    /// <summary>Checks that a page is written in one language: its text, its lang attribute and its headers.</summary>
    private sealed class PageCheck(bool turkish)
    {
        private string Culture => turkish ? "tr" : "en";

        public async Task<string> GetAsync(HttpClient browser, string path, string english, string turkishText) =>
            await ReadAsync(await browser.GetAsync(path, Cancellation), english, turkishText);

        public async Task<string> ReadAsync(HttpResponseMessage response, string english, string turkishText)
        {
            using var _ = response;
            var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Cancellation));

            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.RequestMessage?.RequestUri} answered {response.StatusCode}");
            Assert.Contains($"<html lang=\"{Culture}\">", html, StringComparison.Ordinal);
            Assert.Contains(turkish ? turkishText : english, html, StringComparison.Ordinal);
            Assert.Equal([Culture], response.Content.Headers.ContentLanguage);
            Assert.Contains("Accept-Language", response.Headers.Vary);

            return html;
        }
    }

    /// <summary>Accepts one fixed code, so the tests reach the pages behind MFA without an authenticator.</summary>
    private sealed class AcceptingTotpService : ITotpService
    {
        public string GenerateSecret() => "JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP";

        public long? Verify(string secret, string code, DateTimeOffset now, long? lastAcceptedStep) =>
            code == AuthenticatorCode ? now.ToUnixTimeSeconds() / 30 : null;

        public string CreateUri(string issuer, string accountName, string secret) =>
            $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(accountName)}?secret={secret}";
    }
}
