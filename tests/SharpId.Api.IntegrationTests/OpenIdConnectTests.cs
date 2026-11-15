using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Persistence.Context;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;

namespace SharpId.Api.IntegrationTests;

public abstract class OpenIdConnectTests(DatabaseFixture database)
{
    private const string ClientId = "web";
    private const string Email = "ada.lovelace@example.com";
    private const string ClientSecretValue = "client-secret-for-tests";
    private static readonly TimeSpan LogWriteTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(30);

    private static readonly string[] AccessTokenClaims =
        ["iss", "exp", "iat", "jti", "sub", "scope", "client_id", "oi_prst", "oi_au_id", "oi_tkn_id", "aud", "nbf"];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Authorization_code_flow_with_pkce_issues_tokens_that_validate_through_jwks()
    {
        var (factory, connectionString) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await SetNamesAsync(connectionString, "Ada", "Lovelace");
        await CreateClientAsync(factory.Services, ClientId);

        var tokens = await RunFlowAsync(browser, factory, "openid email");

        var jwks = await JwksAsync(browser);
        var idToken = await ValidateAsync(tokens.GetProperty("id_token").GetString()!, jwks, ClientId);
        Assert.Equal(Email, idToken.GetClaim("email").Value);
        Assert.False(idToken.TryGetClaim("given_name", out _));
        Assert.True(idToken.TryGetClaim("auth_time", out _));

        var accessToken = await ValidateAsync(tokens.GetProperty("access_token").GetString()!, jwks, audience: null);
        Assert.Equal(idToken.Subject, accessToken.Subject);
        Assert.Equal("openid email", accessToken.GetClaim("scope").Value);
        Assert.Equal(ClientId, accessToken.GetClaim("client_id").Value);
        Assert.Equal("at+jwt", accessToken.Typ);
        Assert.Empty(accessToken.Claims.Select(claim => claim.Type).Distinct().Except(AccessTokenClaims));
        Assert.DoesNotContain("lovelace", Base64UrlDecode(accessToken.EncodedPayload), StringComparison.OrdinalIgnoreCase);
        Assert.InRange(tokens.GetProperty("expires_in").GetInt32(), 890, 900);
        Assert.False(tokens.TryGetProperty("refresh_token", out _));

        using var userInfo = await GetUserInfoAsync(browser, tokens.GetProperty("access_token").GetString()!);
        var claims = JsonDocument.Parse(await userInfo.Content.ReadAsStringAsync(Cancellation)).RootElement;
        Assert.Equal(idToken.Subject, claims.GetProperty("sub").GetString());
        Assert.Equal(Email, claims.GetProperty("email").GetString());
        Assert.False(claims.GetProperty("email_verified").GetBoolean());
        Assert.False(claims.TryGetProperty("given_name", out _));
    }

    [Fact]
    public async Task Profile_scope_releases_names_through_the_id_token_and_userinfo()
    {
        var (factory, connectionString) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await SetNamesAsync(connectionString, "Ada", "Lovelace");
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);

        var tokens = await RunFlowAsync(browser, factory, "openid profile");

        var idToken = await ValidateAsync(tokens.GetProperty("id_token").GetString()!, await JwksAsync(browser), ClientId);
        Assert.Equal("Ada Lovelace", idToken.GetClaim("name").Value);
        Assert.False(idToken.TryGetClaim("email", out _));

        using var userInfo = await GetUserInfoAsync(browser, tokens.GetProperty("access_token").GetString()!);
        var claims = JsonDocument.Parse(await userInfo.Content.ReadAsStringAsync(Cancellation)).RootElement;
        Assert.Equal("Ada", claims.GetProperty("given_name").GetString());
        Assert.Equal("Lovelace", claims.GetProperty("family_name").GetString());
        Assert.Equal(JsonValueKind.Number, claims.GetProperty("updated_at").ValueKind);
        Assert.False(claims.TryGetProperty("email", out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("plain")]
    public async Task Requests_without_s256_pkce_are_rejected(string? method)
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);
        var pkce = NewPkce();
        var path = method is null
            ? AuthorizePath(ClientId, "openid", pkce: null)
            : AuthorizePath(ClientId, "openid", pkce: null, ("code_challenge", pkce.Verifier), ("code_challenge_method", method));

        using var response = await browser.GetAsync(path, Cancellation);

        // OpenIddict checks PKCE before the redirect URI, so the error goes to the browser rather than the client.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(Errors.InvalidRequest, await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Discovery_advertises_the_configured_issuer_and_s256_only_whatever_the_host()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var client = factory.CreateBrowser();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/.well-known/openid-configuration");
        request.Headers.Host = "evil.example";

        using var response = await client.SendAsync(request, Cancellation);
        var discovery = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation)).RootElement;

        Assert.Equal(Issuer, discovery.GetProperty("issuer").GetString());
        Assert.Equal(Issuer + ".well-known/jwks", discovery.GetProperty("jwks_uri").GetString());
        Assert.Equal(Issuer + "connect/endsession", discovery.GetProperty("end_session_endpoint").GetString());
        Assert.Equal(["S256"], discovery.GetProperty("code_challenge_methods_supported").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(
            ["authorization_code", "client_credentials", "refresh_token"],
            discovery.GetProperty("grant_types_supported").EnumerateArray().Select(value => value.GetString()).Order());
        Assert.Equal(
            ["client_secret_basic", "client_secret_post"],
            discovery.GetProperty("token_endpoint_auth_methods_supported").EnumerateArray().Select(value => value.GetString()).Order());
        Assert.False(discovery.TryGetProperty("introspection_endpoint", out _));
        Assert.False(discovery.TryGetProperty("revocation_endpoint", out _));
    }

    [Fact]
    public async Task Consent_is_asked_once_and_remembered_for_the_same_scopes()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId);

        using (var first = await browser.GetAsync(AuthorizePath(ClientId, "openid email", NewPkce()), Cancellation))
        {
            var page = await first.Content.ReadAsStringAsync(Cancellation);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Contains("Allow Test App to sign you in with SharpId?", page, StringComparison.Ordinal);
            Assert.Contains("Your email address", page, StringComparison.Ordinal);
            (await SubmitAsync(browser, page, "/connect/authorize", "submit.accept")).Dispose();
        }

        using var second = await browser.GetAsync(AuthorizePath(ClientId, "openid email", NewPkce()), Cancellation);
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.NotNull(QueryValue(second.Headers.Location, "code"));

        using var widened = await browser.GetAsync(AuthorizePath(ClientId, "openid email profile", NewPkce()), Cancellation);
        Assert.Equal(HttpStatusCode.OK, widened.StatusCode);

        using var forced = await browser.GetAsync(AuthorizePath(ClientId, "openid email", NewPkce(), ("prompt", "consent")), Cancellation);
        Assert.Equal(HttpStatusCode.OK, forced.StatusCode);
    }

    [Fact]
    public async Task Denying_consent_returns_access_denied_to_the_client()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId);
        using var consent = await browser.GetAsync(AuthorizePath(ClientId, "openid", NewPkce()), Cancellation);

        using var denied = await SubmitAsync(browser, await consent.Content.ReadAsStringAsync(Cancellation), "/connect/authorize", "submit.deny");

        Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
        Assert.StartsWith(RedirectUri, denied.Headers.Location!.AbsoluteUri, StringComparison.Ordinal);
        Assert.Equal(Errors.AccessDenied, QueryValue(denied.Headers.Location, "error"));
    }

    [Fact]
    public async Task Consent_posts_without_an_antiforgery_token_are_rejected()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId);
        var pkce = NewPkce();
        var fields = new Dictionary<string, string>
        {
            ["client_id"] = ClientId, ["redirect_uri"] = RedirectUri, ["response_type"] = "code", ["scope"] = "openid",
            ["code_challenge"] = pkce.Challenge, ["code_challenge_method"] = "S256", ["submit.accept"] = "yes",
        };

        using var response = await browser.PostAsync("/connect/authorize", new FormUrlEncodedContent(fields), Cancellation);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Prompt_none_answers_login_required_and_consent_required()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        await CreateClientAsync(factory.Services, ClientId);
        using var browser = factory.CreateBrowser();

        using (var anonymous = await browser.GetAsync(AuthorizePath(ClientId, "openid", NewPkce(), ("prompt", "none")), Cancellation))
        {
            Assert.Equal(Errors.LoginRequired, QueryValue(anonymous.Headers.Location, "error"));
        }

        (await RegisterAsync(browser, Email)).Dispose();

        using var signedIn = await browser.GetAsync(AuthorizePath(ClientId, "openid", NewPkce(), ("prompt", "none")), Cancellation);
        Assert.Equal(Errors.ConsentRequired, QueryValue(signedIn.Headers.Location, "error"));
    }

    [Fact]
    public async Task Prompt_login_asks_for_the_password_again_without_looping()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);

        using var challenge = await browser.GetAsync(AuthorizePath(ClientId, "openid", NewPkce(), ("prompt", "login")), Cancellation);
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        Assert.Equal("/account/login", challenge.Headers.Location!.AbsolutePath);
        var returnUrl = QueryValue(challenge.Headers.Location, "ReturnUrl");
        Assert.StartsWith("/connect/authorize?", returnUrl, StringComparison.Ordinal);
        Assert.DoesNotContain("prompt", returnUrl, StringComparison.Ordinal);

        using var login = await LoginAsync(browser, Email, returnUrl);
        using var back = await browser.GetAsync(login.Headers.Location!.OriginalString, Cancellation);

        Assert.Equal(HttpStatusCode.Redirect, back.StatusCode);
        Assert.NotNull(QueryValue(back.Headers.Location, "code"));
    }

    [Fact]
    public async Task Max_age_zero_asks_for_the_password_once_without_looping()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);

        using var challenge = await browser.GetAsync(AuthorizePath(ClientId, "openid", NewPkce(), ("max_age", "0")), Cancellation);
        Assert.Equal("/account/login", challenge.Headers.Location!.AbsolutePath);
        var returnUrl = QueryValue(challenge.Headers.Location, "ReturnUrl");
        Assert.DoesNotContain("max_age", returnUrl, StringComparison.Ordinal);

        using var login = await LoginAsync(browser, Email, returnUrl);
        using var back = await browser.GetAsync(login.Headers.Location!.OriginalString, Cancellation);

        Assert.Equal(HttpStatusCode.Redirect, back.StatusCode);
        Assert.NotNull(QueryValue(back.Headers.Location, "code"));
    }

    [Theory]
    [InlineData(ConsentTypes.External)]
    [InlineData(ConsentTypes.Systematic)]
    public async Task Clients_with_an_unsupported_consent_type_are_rejected_before_sign_in(string consentType)
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        await CreateClientAsync(factory.Services, ClientId, consentType);

        using var response = await browser.GetAsync(AuthorizePath(ClientId, "openid", NewPkce()), Cancellation);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(RedirectUri, response.Headers.Location!.GetLeftPart(UriPartial.Path));
        Assert.Equal(Errors.UnauthorizedClient, QueryValue(response.Headers.Location, "error"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Confidential_clients_redeem_codes_with_client_secret_basic_or_post(bool inHeader)
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit, ClientSecretValue);

        var tokens = await RunFlowAsync(browser, factory, "openid", new ClientSecret(ClientSecretValue, inHeader));

        Assert.True(tokens.TryGetProperty("id_token", out _));
    }

    [Fact]
    public async Task Confidential_clients_cannot_redeem_codes_without_their_secret()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit, ClientSecretValue);
        var pkce = NewPkce();
        var code = await AuthorizeAsync(browser, "openid", pkce);
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        using var response = await PostTokenRequestAsync(client, ClientId, code, pkce.Verifier, new ClientSecret("wrong-secret", InHeader: false));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(Errors.InvalidClient, await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_deactivated_user_loses_the_session_at_the_next_authorization()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);
        await DeactivateAsync(factory);

        using var response = await browser.GetAsync(AuthorizePath(ClientId, "openid", NewPkce()), Cancellation);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/account/login", response.Headers.Location!.AbsolutePath);
        Assert.True(ClearsSession(response));
    }

    [Fact]
    public async Task Userinfo_refuses_a_token_of_a_deactivated_user()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);
        var tokens = await RunFlowAsync(browser, factory, "openid email");
        await DeactivateAsync(factory);

        using var response = await GetUserInfoAsync(browser, tokens.GetProperty("access_token").GetString()!);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("invalid_token", response.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task End_session_with_a_matching_id_token_hint_signs_out_without_asking()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);
        var tokens = await RunFlowAsync(browser, factory, "openid");

        using var response = await browser.GetAsync(EndSessionPath(("id_token_hint", tokens.GetProperty("id_token").GetString()!)), Cancellation);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(PostLogoutRedirectUri, response.Headers.Location!.GetLeftPart(UriPartial.Path));
        Assert.True(ClearsSession(response));
    }

    [Fact]
    public async Task End_session_without_a_hint_asks_before_signing_out()
    {
        var (factory, _) = await StartAsync(("Branding:Name", "Acme ID"));
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId);

        using var page = await browser.GetAsync(EndSessionPath(("client_id", ClientId)), Cancellation);
        var html = await page.Content.ReadAsStringAsync(Cancellation);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("Sign out of Acme ID?", html, StringComparison.Ordinal);
        Assert.Contains("<title>Sign out - Acme ID</title>", html, StringComparison.Ordinal);
        Assert.False(ClearsSession(page));

        using var confirmed = await SubmitAsync(browser, html, "/connect/endsession", "submit.signout");

        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
        Assert.Equal(PostLogoutRedirectUri, confirmed.Headers.Location!.GetLeftPart(UriPartial.Path));
        Assert.True(ClearsSession(confirmed));
    }

    [Fact]
    public async Task End_session_without_a_registered_redirect_lands_on_the_login_page()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();

        using var response = await browser.GetAsync("/connect/endsession", Cancellation);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/account/login", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task End_session_with_an_unregistered_redirect_lands_on_the_login_page_without_signing_out()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId);
        var path = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(
            "/connect/endsession", new Dictionary<string, string?> { ["client_id"] = ClientId, ["post_logout_redirect_uri"] = "https://evil.example/" });

        using var response = await browser.GetAsync(path, Cancellation);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/account/login", response.Headers.Location!.OriginalString);
        Assert.False(ClearsSession(response));
    }

    [Fact]
    public async Task The_login_ui_uses_the_configured_name_and_sharpid_by_default()
    {
        var (branded, _) = await StartAsync(("Branding:Name", "Acme ID"));
        await using (branded)
        {
            using var browser = branded.CreateBrowser();
            var page = await browser.GetStringAsync("/account/login", Cancellation);
            Assert.Contains("Sign in to Acme ID", page, StringComparison.Ordinal);
            Assert.Contains("<title>Sign in - Acme ID</title>", page, StringComparison.Ordinal);
        }

        var (plain, _) = await StartAsync();
        await using (plain)
        {
            using var browser = plain.CreateBrowser();
            Assert.Contains("Sign in to SharpId", await browser.GetStringAsync("/account/login", Cancellation), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Hosts_on_one_database_share_keys_and_sessions_across_restarts()
    {
        var connectionString = await database.CreateDatabaseAsync();
        var first = Start(connectionString);
        await using var second = Start(connectionString);
        using var firstBrowser = first.CreateBrowser();
        using var registered = await RegisterAsync(firstBrowser, Email);
        var cookie = SessionCookie(registered);
        await CreateClientAsync(first.Services, ClientId, ConsentTypes.Implicit);
        var tokens = await RunFlowAsync(firstBrowser, first, "openid");
        var jwks = await JwksAsync(firstBrowser);
        await first.DisposeAsync();

        await using var restarted = Start(connectionString);

        foreach (var host in new[] { second, restarted })
        {
            using var client = host.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost"), HandleCookies = false });
            Assert.Equal(jwks, await JwksAsync(client));
            await ValidateAsync(tokens.GetProperty("id_token").GetString()!, await JwksAsync(client), ClientId);

            using var request = new HttpRequestMessage(HttpMethod.Get, "/");
            request.Headers.Add("Cookie", cookie);
            using var home = await client.SendAsync(request, Cancellation);
            Assert.Equal(HttpStatusCode.OK, home.StatusCode);
        }
    }

    [Fact]
    public async Task Replicas_starting_together_create_one_key_per_purpose()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await RunMigrationsAsync(connectionString);
        await using var first = new SharpIdFactory(Settings(connectionString));
        await using var second = new SharpIdFactory(Settings(connectionString));

        await Task.WhenAll(
            Task.Run(() => first.CreateClient().Dispose(), Cancellation),
            Task.Run(() => second.CreateClient().Dispose(), Cancellation));

        Assert.Equal(2, await database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote("ServerKeys")}"));
        Assert.Equal(await JwksAsync(first.CreateBrowser()), await JwksAsync(second.CreateBrowser()));
    }

    [Fact]
    public async Task Server_and_data_protection_keys_are_stored_as_ciphertext()
    {
        var (factory, connectionString) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await browser.GetAsync("/account/login", Cancellation)).Dispose();
        var encryptor = EncryptionTestDbContext.CreateEncryptor(TestSecrets.MasterSecret);

        var signing = await database.ScalarAsync<string>(
            connectionString,
            $"SELECT {database.Quote("Material")} FROM {database.Quote("ServerKeys")} WHERE {database.Quote("Purpose")} = 'Signing'");
        var dataProtection = await database.ScalarAsync<string>(
            connectionString, $"SELECT {database.Quote("Xml")} FROM {database.Quote("DataProtectionKeys")}");

        Assert.False(signing!.StartsWith("MII", StringComparison.Ordinal));
        Assert.StartsWith("MII", encryptor.Decrypt(signing, "ServerKey.Material"), StringComparison.Ordinal);
        Assert.DoesNotContain("<key", dataProtection, StringComparison.Ordinal);
        Assert.Contains("<masterKey", encryptor.Decrypt(dataProtection!, "DataProtectionKey.Xml"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_flow_leaves_no_tokens_codes_or_personal_data_in_logs_or_token_rows()
    {
        var (factory, connectionString) = await StartAsync(logToDatabase: true);
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId);
        var pkce = NewPkce();
        using var consent = await browser.GetAsync(AuthorizePath(ClientId, "openid email", pkce, ("login_hint", Email)), Cancellation);
        using var approved = await SubmitAsync(browser, await consent.Content.ReadAsStringAsync(Cancellation), "/connect/authorize", "submit.accept");
        var code = QueryValue(approved.Headers.Location, "code")!;
        var tokens = await RedeemAsync(browser, ClientId, code, pkce.Verifier);
        (await GetUserInfoAsync(browser, tokens.GetProperty("access_token").GetString()!)).Dispose();

        var marker = Guid.NewGuid().ToString("N");
        factory.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SharpId.Tests").LogInformation("Marker {Marker}", marker);
        Assert.True(await WaitForLogAsync(connectionString, $"{database.Quote("Message")} LIKE '%{marker}%'"));

        string[] secrets =
        [
            "lovelace", code[..16], pkce.Verifier[..16],
            Signature(tokens.GetProperty("access_token").GetString()!), Signature(tokens.GetProperty("id_token").GetString()!),
        ];

        foreach (var secret in secrets)
        {
            Assert.Equal(0, await CountContainingAsync(connectionString, "Logs", secret, "Message", "MessageTemplate", "Exception", "Properties"));
            Assert.Equal(0, await CountContainingAsync(connectionString, "OpenIddictTokens", secret, "Payload", "Properties", "Subject"));
            Assert.Equal(0, await CountContainingAsync(connectionString, "OpenIddictAuthorizations", secret, "Properties", "Scopes"));
        }

        Assert.Equal(0, await CountContainingAsync(connectionString, "OpenIddictTokens", "lovelace", "ReferenceId"));
    }

    [Theory]
    [InlineData("203.0.113.9", null, null)]
    [InlineData("203.0.113.9", "https", null)]
    [InlineData("127.0.0.1", "https", null)]
    [InlineData("::1", "https", null)]
    [InlineData("203.0.113.9", "https", "10.0.0.0/8")]
    [InlineData("127.0.0.1", "https", "10.0.0.0/8")]
    [InlineData("::1", "https", "10.0.0.0/8")]
    public async Task Plain_http_is_rejected_while_https_is_required_even_if_an_untrusted_proxy_claims_https(
        string remoteAddress, string? forwardedProto, string? knownNetwork)
    {
        // The in-memory server has no remote address, which ForwardedHeaders would treat as trusted.
        var (factory, _) = await StartAsync(
            configureServices: services => services.AddSingleton<IStartupFilter>(new FixedRemoteAddress(IPAddress.Parse(remoteAddress))),
            knownNetwork is null ? [] : [("Proxy:KnownNetworks:0", knownNetwork)]);
        await using var host = factory;
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("http://localhost") });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/.well-known/openid-configuration");

        if (forwardedProto is not null)
        {
            request.Headers.Add("X-Forwarded-Proto", forwardedProto);
        }

        using var response = await client.SendAsync(request, Cancellation);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_trusted_proxy_can_report_https()
    {
        var (factory, _) = await StartAsync(
            configureServices: services => services.AddSingleton<IStartupFilter>(new FixedRemoteAddress(IPAddress.Parse("10.1.2.3"))),
            ("Proxy:KnownNetworks:0", "10.0.0.0/8"));
        await using var host = factory;
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("http://localhost") });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/.well-known/openid-configuration");
        request.Headers.Add("X-Forwarded-Proto", "https");

        using var response = await client.SendAsync(request, Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Requests_wait_with_503_until_the_keys_load_and_then_succeed()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = new SharpIdFactory(new Dictionary<string, string?>(Settings(connectionString)) { ["Database:AutoMigrate"] = "false" });
        using var client = factory.CreateBrowser();

        using (var waiting = await client.GetAsync("/account/login", Cancellation))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, waiting.StatusCode);
            Assert.Equal("5", waiting.Headers.RetryAfter?.ToString());
        }

        using (var discovery = await client.GetAsync("/.well-known/openid-configuration", Cancellation))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, discovery.StatusCode);
        }

        using (var live = await client.GetAsync("/health/live", Cancellation))
        {
            Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        }

        await RunMigrationsAsync(connectionString);

        Assert.True(await WaitUntilReadyAsync(client));
        using var login = await client.GetAsync("/account/login", Cancellation);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    private async Task<JsonElement> RunFlowAsync(HttpClient browser, SharpIdFactory factory, string scope, ClientSecret? secret = null)
    {
        var pkce = NewPkce();
        var code = await AuthorizeAsync(browser, scope, pkce);
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        return await RedeemAsync(client, ClientId, code, pkce.Verifier, secret);
    }

    private static async Task<string> AuthorizeAsync(HttpClient browser, string scope, Pkce pkce)
    {
        var response = await browser.GetAsync(AuthorizePath(ClientId, scope, pkce), Cancellation);

        if (response.StatusCode == HttpStatusCode.OK)
        {
            var page = await response.Content.ReadAsStringAsync(Cancellation);
            response.Dispose();
            response = await SubmitAsync(browser, page, "/connect/authorize", "submit.accept");
        }

        using (response)
        {
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("state-123", QueryValue(response.Headers.Location, "state"));

            return QueryValue(response.Headers.Location, "code")!;
        }
    }

    private static Task<HttpResponseMessage> GetUserInfoAsync(HttpClient client, string accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/connect/userinfo");
        request.Headers.Authorization = new("Bearer", accessToken);

        return client.SendAsync(request, Cancellation);
    }

    private static string EndSessionPath(params (string Name, string Value)[] extra) =>
        Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(
            "/connect/endsession",
            extra.Select(parameter => KeyValuePair.Create(parameter.Name, (string?)parameter.Value))
                .Append(KeyValuePair.Create("post_logout_redirect_uri", (string?)PostLogoutRedirectUri)));

    private static async Task DeactivateAsync(SharpIdFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<IUserRepository>().FindByEmailAsync(Email, Cancellation);
        user!.Deactivate();
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
    }

    private async Task SetNamesAsync(string connectionString, string firstName, string lastName)
    {
        var encryptor = EncryptionTestDbContext.CreateEncryptor(TestSecrets.MasterSecret);

        await database.ExecuteAsync(
            connectionString,
            $"UPDATE {database.Quote("Users")} SET {database.Quote("FirstName")} = '{encryptor.Encrypt(firstName, "User.FirstName")}', "
            + $"{database.Quote("LastName")} = '{encryptor.Encrypt(lastName, "User.LastName")}'");
    }

    private async Task RunMigrationsAsync(string connectionString)
    {
        await using var factory = new SharpIdFactory(new Dictionary<string, string?>(Settings(connectionString)) { ["Database:AutoMigrate"] = "false" });
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SharpIdDbContext>().Database.MigrateAsync(Cancellation);
    }

    private static async Task<bool> WaitUntilReadyAsync(HttpClient client)
    {
        var deadline = DateTimeOffset.UtcNow + ReadyTimeout;

        while (DateTimeOffset.UtcNow < deadline)
        {
            using var ready = await client.GetAsync("/health/ready", Cancellation);

            if (ready.StatusCode == HttpStatusCode.OK)
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), Cancellation);
        }

        return false;
    }

    private Task<int> CountContainingAsync(string connectionString, string table, string value, params string[] columns) =>
        database.ScalarAsync<int>(
            connectionString,
            $"SELECT COUNT(*) FROM {database.Quote(table)} WHERE "
            + string.Join(" OR ", columns.Select(column => $"LOWER({database.Quote(column)}) LIKE '%{value.ToLowerInvariant()}%'")));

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

    private static string Signature(string jwt) => jwt.Split('.')[2][..16];

    private static string Base64UrlDecode(string value) => Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Decode(value);

    private SharpIdFactory Start(string connectionString)
    {
        var factory = new SharpIdFactory(Settings(connectionString));
        factory.CreateClient().Dispose();

        return factory;
    }

    private Task<(SharpIdFactory Factory, string ConnectionString)> StartAsync(params (string Key, string Value)[] settings) =>
        StartAsync(logToDatabase: false, configureServices: null, settings);

    private Task<(SharpIdFactory Factory, string ConnectionString)> StartAsync(bool logToDatabase) =>
        StartAsync(logToDatabase, configureServices: null, []);

    private Task<(SharpIdFactory Factory, string ConnectionString)> StartAsync(
        Action<IServiceCollection> configureServices, params (string Key, string Value)[] settings) =>
        StartAsync(logToDatabase: false, configureServices, settings);

    private async Task<(SharpIdFactory Factory, string ConnectionString)> StartAsync(
        bool logToDatabase, Action<IServiceCollection>? configureServices, (string Key, string Value)[] settings)
    {
        var connectionString = await database.CreateDatabaseAsync();
        var values = new Dictionary<string, string?>(Settings(connectionString))
        {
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

    private Dictionary<string, string?> Settings(string connectionString) => new()
    {
        ["Database:Provider"] = database.Provider.ToString(),
        ["Database:ConnectionString"] = connectionString,
        ["Logging:Database:Enabled"] = "false",
    };
}

public sealed class PostgreSqlOpenIdConnectTests(PostgreSqlFixture database)
    : OpenIdConnectTests(database), IClassFixture<PostgreSqlFixture>;

public sealed class SqlServerOpenIdConnectTests(SqlServerFixture database)
    : OpenIdConnectTests(database), IClassFixture<SqlServerFixture>;
