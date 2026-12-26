using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Application.Clients;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static SharpId.Api.IntegrationTests.Infrastructure.AdminApiClient;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;

namespace SharpId.Api.IntegrationTests;

/// <summary>The resource parameter of RFC 8707, URL resources and user-only scopes.</summary>
public abstract class ResourceIndicatorTests(DatabaseFixture database)
{
    private const string ClientId = "assistant";
    private const string WorkerId = "worker";
    private const string Email = "ada.lovelace@example.com";
    private const string Mcp = "https://mcp.example.com/mcp";
    private const string Calendar = "https://calendar.example.com/mcp";
    private const string Read = "meetings.read";
    private const string Write = "meetings.write";
    private const string CalendarRead = "calendar.read";

    // Scopes, resources separated by a space, and the error both endpoints answer.
    private static readonly (string Scope, string Resources, string Error)[] RefusedRequests =
    [
        (Read, "https://unknown.example.com/mcp", Errors.InvalidTarget),
        (Read, Mcp + "/", Errors.InvalidTarget),
        (Read, "https://MCP.example.com/mcp", Errors.InvalidTarget),
        (Write, $"{Mcp} {Calendar}", Errors.InvalidTarget),
        (Read, $"{Mcp} {Mcp}", Errors.InvalidTarget),
        ($"{Read} {CalendarRead}", Mcp, Errors.InvalidScope),
        ($"{Read} plain", Mcp, Errors.InvalidScope),

        // OpenIddict answers these itself, since RFC 8707 allows only absolute URIs without a fragment.
        (Read, "meetings-api", Errors.InvalidRequest),
        (Read, Mcp + "#tools", Errors.InvalidRequest),
    ];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_authorize_endpoint_refuses_resources_the_requested_scopes_do_not_share()
    {
        await using var factory = await StartAsync();
        using var browser = factory.CreateBrowser();
        await CreateAssistantAsync(browser);
        (await RegisterAsync(browser, Email)).Dispose();

        foreach (var (scope, resources, error) in RefusedRequests.Append(("openid email", Mcp, Errors.InvalidTarget)))
        {
            using var response = await browser.GetAsync(AuthorizeUrl(scope, NewPkce(), resources.Split(' ')), Cancellation);
            var body = await response.Content.ReadAsStringAsync(Cancellation);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains($"error:{error}\n", body.Replace("\r", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Client_credentials_refuse_resources_the_requested_scopes_do_not_share()
    {
        await using var factory = await StartAsync();
        using var client = factory.CreateBrowser();
        var secret = await CreateWorkerAsync(client, Worker(WorkerId, Read, Write, CalendarRead, "plain"));

        foreach (var (scope, resources, error) in RefusedRequests.Append((string.Empty, Mcp, Errors.InvalidTarget)))
        {
            using var response = await PostClientCredentialsAsync(client, secret, scope, resources.Split(' '));

            await AssertErrorAsync(response, error);
        }
    }

    [Fact]
    public async Task A_requested_resource_is_the_only_audience_and_reaches_no_other_claim()
    {
        await using var factory = await StartAsync();
        using var browser = factory.CreateBrowser();
        await CreateAssistantAsync(browser);
        (await RegisterAsync(browser, Email)).Dispose();

        // meetings.write lists a second resource, which stays out of aud.
        var tokens = await RunFlowAsync(browser, $"openid email {Read} {Write}", Mcp);

        var accessToken = await ValidateAsync(AccessToken(tokens), await JwksAsync(browser), Mcp);
        Assert.Equal(JsonValueKind.String, Payload(accessToken).GetProperty("aud").ValueKind);
        Assert.Equal(Mcp, Payload(accessToken).GetProperty("aud").GetString());
        Assert.Equal(["aud"], ClaimsContaining(accessToken, "mcp.example.com"));
        var idToken = await ValidateAsync(tokens.GetProperty("id_token").GetString()!, await JwksAsync(browser), ClientId);
        Assert.Empty(ClaimsContaining(idToken, "mcp.example.com"));
        Assert.Empty(ClaimsContaining(idToken, "calendar.example.com"));
        Assert.DoesNotContain(idToken.Claims, claim => claim.Type.Contains("resource", StringComparison.Ordinal));

        using var request = new HttpRequestMessage(HttpMethod.Get, "/connect/userinfo");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken(tokens));
        using var userInfo = await browser.SendAsync(request, Cancellation);
        Assert.Equal(["email", "email_verified", "sub"], (await ReadJsonAsync(userInfo)).EnumerateObject().Select(claim => claim.Name).Order());
    }

    [Fact]
    public async Task Resource_servers_can_rely_on_the_token_type_the_issuer_and_one_subject_for_every_client()
    {
        await using var factory = await StartAsync();
        using var browser = factory.CreateBrowser();
        await CreateAssistantAsync(browser);
        var admin = await AdminTokenAsync(browser);
        await WriteAsync(browser, HttpMethod.Post, "/api/v1/clients", admin, WebClient("other", Read) with { ConsentType = "Implicit" });
        (await RegisterAsync(browser, Email)).Dispose();
        var discovery = JsonDocument.Parse(await browser.GetStringAsync("/.well-known/openid-configuration", Cancellation)).RootElement;

        var token = new JsonWebToken(AccessToken(await RunFlowAsync(browser, Read, Mcp)));
        var other = new JsonWebToken(AccessToken(await RunFlowAsync(browser, Read, Mcp, clientId: "other")));

        Assert.Equal("at+jwt", token.Typ);
        Assert.Equal("https://auth.example.com/", token.Issuer);
        Assert.Equal(discovery.GetProperty("issuer").GetString(), token.Issuer);
        Assert.Equal(token.Subject, other.Subject);
        Assert.Equal(["assistant", "other"], new[] { token, other }.Select(jwt => jwt.GetClaim("client_id").Value));
    }

    [Fact]
    public async Task A_code_is_redeemed_only_for_its_own_resource_and_survives_a_refused_request()
    {
        await using var factory = await StartAsync();
        using var browser = factory.CreateBrowser();
        await CreateAssistantAsync(browser);
        (await RegisterAsync(browser, Email)).Dispose();
        var pkce = NewPkce();
        var code = await AuthorizeAsync(browser, $"{Read} {Write}", pkce, Mcp);

        using var different = await RedeemAsync(browser, code, pkce, Calendar);
        using var trailingSlash = await RedeemAsync(browser, code, pkce, Mcp + "/");
        using var two = await RedeemAsync(browser, code, pkce, Mcp, Calendar);
        using var same = await RedeemAsync(browser, code, pkce, Mcp);

        await AssertErrorAsync(different, Errors.InvalidTarget);
        await AssertErrorAsync(trailingSlash, Errors.InvalidTarget);
        await AssertErrorAsync(two, Errors.InvalidTarget);
        Assert.Equal([Mcp], await AudiencesAsync(same));
    }

    [Fact]
    public async Task A_grant_without_a_resource_accepts_none_later_and_keeps_every_resource_of_its_scopes()
    {
        await using var factory = await StartAsync();
        using var browser = factory.CreateBrowser();
        await CreateAssistantAsync(browser);
        (await RegisterAsync(browser, Email)).Dispose();
        var pkce = NewPkce();
        var code = await AuthorizeAsync(browser, $"openid offline_access {Read} {CalendarRead} plain", pkce);

        using var unexpected = await RedeemAsync(browser, code, pkce, Mcp);
        using var redeemed = await RedeemAsync(browser, code, pkce);
        var refreshToken = (await ReadJsonAsync(redeemed)).GetProperty("refresh_token").GetString()!;
        using var unexpectedRefresh = await RefreshAsync(browser, refreshToken, scope: null, Mcp);
        await SetResourcesAsync(browser, Read, "meetings-api");
        using var refreshed = await RefreshAsync(browser, refreshToken);

        await AssertErrorAsync(unexpected, Errors.InvalidTarget);
        Assert.Equal([Calendar, Mcp], await AudiencesAsync(redeemed));
        await AssertErrorAsync(unexpectedRefresh, Errors.InvalidTarget);
        Assert.Equal([Calendar, "meetings-api"], await AudiencesAsync(refreshed));
    }

    [Fact]
    public async Task A_refresh_keeps_the_resource_and_a_refused_one_does_not_use_up_the_refresh_token()
    {
        await using var factory = await StartAsync();
        using var browser = factory.CreateBrowser();
        await CreateAssistantAsync(browser);
        (await RegisterAsync(browser, Email)).Dispose();
        var first = RefreshToken(await RunFlowAsync(browser, $"openid offline_access {Write}", Mcp));

        using var different = await RefreshAsync(browser, first, scope: null, Calendar);
        using var without = await RefreshAsync(browser, first);
        var tokens = await ReadJsonAsync(without);
        using var with = await RefreshAsync(browser, RefreshToken(tokens), scope: null, Mcp);

        await AssertErrorAsync(different, Errors.InvalidTarget);
        Assert.Equal([Mcp], await AudiencesAsync(without));
        Assert.Empty(ClaimsContaining(new JsonWebToken(tokens.GetProperty("id_token").GetString()!), "mcp.example.com"));
        Assert.Equal([Mcp], await AudiencesAsync(with));
    }

    [Fact]
    public async Task A_refresh_fails_while_none_of_its_scopes_lists_the_bound_resource()
    {
        await using var factory = await StartAsync();
        using var browser = factory.CreateBrowser();
        await CreateAssistantAsync(browser);
        (await RegisterAsync(browser, Email)).Dispose();
        var refreshToken = RefreshToken(await RunFlowAsync(browser, $"openid offline_access {Read}", Mcp));

        using var narrowedAway = await RefreshAsync(browser, refreshToken, scope: "openid");
        await SetResourcesAsync(browser, Read, Calendar);
        using var lost = await RefreshAsync(browser, refreshToken);
        using var lostButNamed = await RefreshAsync(browser, refreshToken, scope: null, Mcp);
        await SetResourcesAsync(browser, Read, Mcp, Calendar);
        using var narrowed = await RefreshAsync(browser, refreshToken, scope: Read);

        await AssertErrorAsync(narrowedAway, Errors.InvalidTarget);
        await AssertErrorAsync(lost, Errors.InvalidTarget);
        await AssertErrorAsync(lostButNamed, Errors.InvalidTarget);
        Assert.Equal([Mcp], await AudiencesAsync(narrowed));
    }

    [Fact]
    public async Task A_code_fails_once_its_scope_lost_the_resource()
    {
        await using var factory = await StartAsync();
        using var browser = factory.CreateBrowser();
        await CreateAssistantAsync(browser);
        (await RegisterAsync(browser, Email)).Dispose();
        var pkce = NewPkce();
        var code = await AuthorizeAsync(browser, Read, pkce, Mcp);
        await SetResourcesAsync(browser, Read);

        using var response = await RedeemAsync(browser, code, pkce);

        await AssertErrorAsync(response, Errors.InvalidTarget);
    }

    [Fact]
    public async Task Consent_is_asked_separately_for_each_resource_and_again_for_more_scopes()
    {
        await using var factory = await StartAsync();
        using var browser = factory.CreateBrowser();
        await CreateAssistantAsync(browser, consentType: "Explicit");
        (await RegisterAsync(browser, Email)).Dispose();

        // A consent from before resources could be requested has no properties.
        await GrantConsentWithoutPropertiesAsync(factory, browser, Read, Write);
        Assert.False(await AsksForConsentAsync(browser, $"{Read} {Write}"));

        Assert.True(await AsksForConsentAsync(browser, Write, Mcp));
        await ApproveAsync(browser, Write, Mcp);
        Assert.False(await AsksForConsentAsync(browser, Write, Mcp));
        Assert.False(await AsksForConsentAsync(browser, Write));
        Assert.True(await AsksForConsentAsync(browser, Write, Calendar));

        Assert.True(await AsksForConsentAsync(browser, $"{Read} {Write}", Mcp));
        await ApproveAsync(browser, $"{Read} {Write}", Mcp);
        Assert.False(await AsksForConsentAsync(browser, Read, Mcp));

        using var silent = await browser.GetAsync(AuthorizeUrl(Write, NewPkce(), [Calendar]) + "&prompt=none", Cancellation);
        Assert.Equal(Errors.ConsentRequired, QueryValue(silent.Headers.Location, "error"));
    }

    [Fact]
    public async Task The_resource_survives_the_login_redirect()
    {
        await using var factory = await StartAsync();
        using var registration = factory.CreateBrowser();
        await CreateAssistantAsync(registration);
        (await RegisterAsync(registration, Email)).Dispose();
        using var browser = factory.CreateBrowser();
        var pkce = NewPkce();

        using var challenge = await browser.GetAsync(AuthorizeUrl($"{Read} {Write}", pkce, [Mcp]), Cancellation);
        using var login = await LoginAsync(browser, Email, QueryValue(challenge.Headers.Location, "ReturnUrl"));
        using var authorized = await browser.GetAsync(login.Headers.Location, Cancellation);
        using var redeemed = await RedeemAsync(browser, QueryValue(authorized.Headers.Location, "code")!, pkce);

        Assert.Equal("/account/login", challenge.Headers.Location!.AbsolutePath);
        Assert.Equal([Mcp], await AudiencesAsync(redeemed));
    }

    [Fact]
    public async Task A_consent_form_accepted_with_a_changed_resource_is_refused()
    {
        await using var factory = await StartAsync();
        using var browser = factory.CreateBrowser();
        await CreateAssistantAsync(browser, consentType: "Explicit");
        (await RegisterAsync(browser, Email)).Dispose();
        var page = await browser.GetStringAsync(AuthorizeUrl(Read, NewPkce(), [Mcp]), Cancellation);
        Assert.Equal(Mcp, HiddenValue(page, "resource"));

        foreach (var (resource, error) in new[] { (Calendar, Errors.InvalidScope), (Mcp + "/", Errors.InvalidTarget) })
        {
            var changed = page.Replace($"value=\"{Mcp}\"", $"value=\"{resource}\"", StringComparison.Ordinal);
            Assert.Equal(resource, HiddenValue(changed, "resource"));
            using var response = await SubmitAsync(browser, changed, "/connect/authorize", "submit.accept");

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains($"error:{error}", await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        }

        Assert.True(await AsksForConsentAsync(browser, Read, Mcp));
    }

    [Fact]
    public async Task Client_credentials_issue_tokens_for_the_requested_resource_or_for_every_one()
    {
        await using var factory = await StartAsync();
        using var client = factory.CreateBrowser();
        var secret = await CreateWorkerAsync(client, Worker(WorkerId, Read, Write, CalendarRead));

        using var with = await PostClientCredentialsAsync(client, secret, $"{Read} {Write}", Mcp);
        using var without = await PostClientCredentialsAsync(client, secret, $"{Read} {Write}");

        Assert.Equal([Mcp], await AudiencesAsync(with));
        Assert.Equal([Calendar, Mcp], await AudiencesAsync(without));
        Assert.Equal(["aud"], ClaimsContaining(new JsonWebToken(AccessToken(await ReadJsonAsync(with))), "mcp.example.com"));
    }

    [Fact]
    public async Task A_user_only_scope_is_refused_for_client_credentials_even_with_both_grants()
    {
        await using var factory = await StartAsync();
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        await CreateScopesAsync(browser, admin);
        var client = Worker(WorkerId, Read, Write) with
        {
            GrantTypes = ["authorization_code", "client_credentials"],
            RedirectUris = [RedirectUri],
            ConsentType = "Implicit",
        };
        var secret = await CreateWorkerAsync(browser, client, createScopes: false);

        // The flag takes effect on a client that already has the scope.
        var updated = await WriteAsync(browser, HttpMethod.Put, "/api/v1/scopes/" + Read, admin, new { resources = new[] { Mcp }, userOnly = true });
        using var refused = await PostClientCredentialsAsync(browser, secret, $"{Read} {Write}");
        using var refusedWithResource = await PostClientCredentialsAsync(browser, secret, Read, Mcp);
        using var other = await PostClientCredentialsAsync(browser, secret, Write);

        (await RegisterAsync(browser, Email)).Dispose();
        var pkce = NewPkce();
        var code = await AuthorizeAsync(browser, Read, pkce, clientId: WorkerId);
        var forUser = await OidcTestClient.RedeemAsync(browser, WorkerId, code, pkce.Verifier, new ClientSecret(secret, InHeader: true));

        Assert.True(updated.GetProperty("userOnly").GetBoolean());
        await AssertErrorAsync(refused, Errors.InvalidScope);
        await AssertErrorAsync(refusedWithResource, Errors.InvalidScope);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.Equal([Mcp], new JsonWebToken(AccessToken(forUser)).Audiences);
    }

    [Fact]
    public async Task The_admin_api_refuses_a_user_only_scope_for_a_client_with_client_credentials_alone()
    {
        await using var factory = await StartAsync();
        using var client = factory.CreateBrowser();
        await CreateWorkerAsync(client, Worker(WorkerId, Write));
        var admin = await AdminTokenAsync(client);
        await WriteAsync(client, HttpMethod.Post, "/api/v1/scopes", admin, new { name = "profile.read", resources = new[] { Mcp }, userOnly = true });

        using var created = await SendAsync(client, HttpMethod.Post, "/api/v1/clients", admin, Worker("other", "profile.read"));
        using var updated = await SendAsync(client, HttpMethod.Put, "/api/v1/clients/" + WorkerId, admin, Worker(WorkerId, Write, "profile.read"));
        var scopes = (await GetJsonAsync(client, admin, "/api/v1/scopes")).GetProperty("items").EnumerateArray()
            .Where(scope => scope.GetProperty("userOnly").GetBoolean())
            .Select(scope => scope.GetProperty("name").GetString());

        await AssertProblemAsync(created, HttpStatusCode.BadRequest, "client.invalid", "scopes");
        await AssertProblemAsync(updated, HttpStatusCode.BadRequest, "client.invalid", "scopes");
        Assert.Equal(["openid", "profile", "email", "phone", "offline_access", "profile.read"], scopes);
    }

    [Fact]
    public async Task A_restart_only_warns_when_a_declared_client_exists_and_its_scope_became_user_only()
    {
        const string Secret = "declared-worker-secret-0123456789abcdef";
        var connectionString = await database.CreateDatabaseAsync();
        (string, string)[] declared =
        [
            ("Bootstrap:Scopes:0:Name", Read),
            ("Bootstrap:Scopes:0:Resources:0", Mcp),
            ("Bootstrap:Clients:0:ClientId", WorkerId),
            ("Bootstrap:Clients:0:ClientSecret", Secret),
            ("Bootstrap:Clients:0:Type", "Confidential"),
            ("Bootstrap:Clients:0:GrantTypes:0", "client_credentials"),
            ("Bootstrap:Clients:0:Scopes:0", Read),
        ];

        await using (var first = await StartAdminAsync(database, connectionString, settings: declared))
        {
            using var client = first.CreateBrowser();
            using var before = await PostClientCredentialsAsync(client, Secret, Read);
            Assert.Equal([Mcp], await AudiencesAsync(before));
            await WriteAsync(
                client, HttpMethod.Put, "/api/v1/scopes/" + Read, await AdminTokenAsync(client), new { resources = new[] { Mcp }, userOnly = true });
        }

        var logger = new ListLogger<ClientService>();
        await using var second = await StartAdminAsync(
            database, connectionString, settings: declared, configureServices: services => services.AddSingleton<ILogger<ClientService>>(logger));
        using var restarted = second.CreateBrowser();
        var stored = await GetJsonAsync(restarted, await AdminTokenAsync(restarted), "/api/v1/clients/" + WorkerId);
        using var refused = await PostClientCredentialsAsync(restarted, Secret, Read);

        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning).Message;
        Assert.Contains(WorkerId, warning, StringComparison.Ordinal);
        Assert.Contains(Read, warning, StringComparison.Ordinal);
        Assert.Equal([Read], Strings(stored.GetProperty("scopes")));
        await AssertErrorAsync(refused, Errors.InvalidScope);
    }

    [Fact]
    public async Task A_url_resource_and_the_user_only_flag_are_stored_as_declared()
    {
        await using var factory = await StartAsync(
            ("Server:RequireHttps", "false"),
            ("Bootstrap:Scopes:0:Name", Read),
            ("Bootstrap:Scopes:0:Resources:0", "https://MCP.example.com/mcp/?team=a+b&x=1"),
            ("Bootstrap:Scopes:0:Resources:1", "http://localhost:8000/mcp"),
            ("Bootstrap:Scopes:0:UserOnly", "true"),
            ("Bootstrap:Scopes:1:Name", Write),
            ("Bootstrap:Scopes:1:Resources:0", "https://MCP.example.com/mcp/?team=a+b&x=1"),
            ("Bootstrap:Clients:0:ClientId", ClientId),
            ("Bootstrap:Clients:0:Type", "Public"),
            ("Bootstrap:Clients:0:ConsentType", "Implicit"),
            ("Bootstrap:Clients:0:GrantTypes:0", "authorization_code"),
            ("Bootstrap:Clients:0:RedirectUris:0", RedirectUri),
            ("Bootstrap:Clients:0:Scopes:0", Read),
            ("Bootstrap:Clients:0:Scopes:1", Write));
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        (await RegisterAsync(browser, Email)).Dispose();

        var stored = await GetJsonAsync(browser, admin, "/api/v1/scopes/" + Read);
        using var elsewhere = await browser.GetAsync(AuthorizeUrl($"{Read} {Write}", NewPkce(), ["http://localhost:8000/mcp"]), Cancellation);
        var tokens = await RunFlowAsync(browser, $"{Read} {Write}", "https://MCP.example.com/mcp/?team=a+b&x=1");

        Assert.Equal(["http://localhost:8000/mcp", "https://MCP.example.com/mcp/?team=a+b&x=1"], Strings(stored.GetProperty("resources")));
        Assert.True(stored.GetProperty("userOnly").GetBoolean());
        Assert.False((await GetJsonAsync(browser, admin, "/api/v1/scopes/" + Write)).GetProperty("userOnly").GetBoolean());
        Assert.Contains(Errors.InvalidScope, await elsewhere.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Equal(["https://MCP.example.com/mcp/?team=a+b&x=1"], new JsonWebToken(AccessToken(tokens)).Audiences);
    }

    private static string AuthorizeUrl(string scope, Pkce pkce, string[] resources, string clientId = ClientId) =>
        resources.Aggregate(AuthorizePath(clientId, scope, pkce), (path, resource) => QueryHelpers.AddQueryString(path, "resource", resource));

    /// <summary>Asks for a code, which the test's implicit or already approved clients get at once.</summary>
    private static async Task<string> AuthorizeAsync(HttpClient browser, string scope, Pkce pkce, string? resource = null, string clientId = ClientId)
    {
        using var response = await browser.GetAsync(AuthorizeUrl(scope, pkce, Optional(resource), clientId), Cancellation);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        return QueryValue(response.Headers.Location, "code") ?? throw new InvalidOperationException(response.Headers.Location?.ToString());
    }

    private static async Task<JsonElement> RunFlowAsync(HttpClient browser, string scope, string? resource, string clientId = ClientId)
    {
        var pkce = NewPkce();
        using var response = await RedeemAsync(browser, await AuthorizeAsync(browser, scope, pkce, resource, clientId), pkce, clientId, Optional(resource));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return await ReadJsonAsync(response);
    }

    private static Task<HttpResponseMessage> RedeemAsync(HttpClient client, string code, Pkce pkce, params string[] resources) =>
        RedeemAsync(client, code, pkce, ClientId, resources);

    private static Task<HttpResponseMessage> RedeemAsync(HttpClient client, string code, Pkce pkce, string clientId, string[] resources) =>
        PostTokenAsync(client, clientId, secret: null,
        [
            ("grant_type", "authorization_code"), ("code", code), ("redirect_uri", RedirectUri), ("code_verifier", pkce.Verifier),
            .. resources.Select(resource => ("resource", resource)),
        ]);

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken, string? scope = null, params string[] resources) =>
        PostTokenAsync(client, ClientId, secret: null,
        [
            ("grant_type", "refresh_token"), ("refresh_token", refreshToken),
            .. Optional(scope).Select(value => ("scope", value)),
            .. resources.Select(resource => ("resource", resource)),
        ]);

    private static Task<HttpResponseMessage> PostClientCredentialsAsync(HttpClient client, string secret, string scope, params string[] resources) =>
        PostTokenAsync(client, WorkerId, secret,
            [("grant_type", "client_credentials"), ("scope", scope), .. resources.Select(resource => ("resource", resource))]);

    private static async Task<bool> AsksForConsentAsync(HttpClient browser, string scope, string? resource = null)
    {
        using var response = await browser.GetAsync(AuthorizeUrl(scope, NewPkce(), Optional(resource)), Cancellation);

        if (response.StatusCode == HttpStatusCode.Redirect)
        {
            Assert.NotNull(QueryValue(response.Headers.Location, "code"));

            return false;
        }

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return true;
    }

    private static async Task ApproveAsync(HttpClient browser, string scope, string resource)
    {
        var page = await browser.GetStringAsync(AuthorizeUrl(scope, NewPkce(), [resource]), Cancellation);
        using var response = await SubmitAsync(browser, page, "/connect/authorize", "submit.accept");

        Assert.NotNull(QueryValue(response.Headers.Location, "code"));
    }

    private static async Task GrantConsentWithoutPropertiesAsync(SharpIdFactory factory, HttpClient browser, params string[] scopes)
    {
        var admin = await AdminTokenAsync(browser);
        var user = (await GetJsonAsync(browser, admin, "/api/v1/users")).GetProperty("items")[0].GetProperty("id").GetString();
        await using var scope = factory.Services.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var application = await applications.FindByClientIdAsync(ClientId, Cancellation);
        var descriptor = new OpenIddictAuthorizationDescriptor
        {
            ApplicationId = await applications.GetIdAsync(application!, Cancellation),
            CreationDate = DateTimeOffset.UtcNow,
            Status = Statuses.Valid,
            Subject = user,
            Type = AuthorizationTypes.Permanent,
        };
        descriptor.Scopes.UnionWith(scopes);
        await scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>().CreateAsync(descriptor, Cancellation);
    }

    private static async Task CreateAssistantAsync(HttpClient client, string consentType = "Implicit")
    {
        var admin = await AdminTokenAsync(client);
        await CreateScopesAsync(client, admin);
        await WriteAsync(client, HttpMethod.Post, "/api/v1/clients", admin,
            WebClient(ClientId, "openid", "email", "offline_access", Read, Write, CalendarRead, "plain") with { ConsentType = consentType });
    }

    /// <summary>Creates a confidential client, by default with the scopes it uses, and returns its secret.</summary>
    private static async Task<string> CreateWorkerAsync(HttpClient client, ClientBody worker, bool createScopes = true)
    {
        var admin = await AdminTokenAsync(client);

        if (createScopes)
        {
            await CreateScopesAsync(client, admin);
        }

        return (await WriteAsync(client, HttpMethod.Post, "/api/v1/clients", admin, worker)).GetProperty("clientSecret").GetString()!;
    }

    private static async Task CreateScopesAsync(HttpClient client, string admin)
    {
        foreach (var (name, resources) in new (string, string[])[]
        {
            (Read, [Mcp]), (Write, [Mcp, Calendar]), (CalendarRead, [Calendar]), ("plain", []),
        })
        {
            await WriteAsync(client, HttpMethod.Post, "/api/v1/scopes", admin, new { name, resources });
        }
    }

    private static async Task SetResourcesAsync(HttpClient client, string scope, params string[] resources) =>
        await WriteAsync(client, HttpMethod.Put, "/api/v1/scopes/" + scope, await AdminTokenAsync(client), new { resources });

    private static async Task AssertErrorAsync(HttpResponseMessage response, string error)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(error, (await ReadJsonAsync(response)).GetProperty("error").GetString());
    }

    private static async Task<IEnumerable<string>> AudiencesAsync(HttpResponseMessage response)
    {
        var body = await ReadJsonAsync(response);

        Assert.True(response.IsSuccessStatusCode, body.ToString());

        return new JsonWebToken(AccessToken(body)).Audiences.Order(StringComparer.Ordinal);
    }

    private static IEnumerable<string> ClaimsContaining(JsonWebToken token, string text) =>
        Payload(token).EnumerateObject()
            .Where(claim => claim.Value.GetRawText().Contains(text, StringComparison.OrdinalIgnoreCase))
            .Select(claim => claim.Name);

    private static JsonElement Payload(JsonWebToken token) => JsonDocument.Parse(Base64UrlEncoder.Decode(token.EncodedPayload)).RootElement;

    private static string AccessToken(JsonElement tokens) => tokens.GetProperty("access_token").GetString()!;

    private static string RefreshToken(JsonElement tokens) => tokens.GetProperty("refresh_token").GetString()!;

    private static string[] Optional(string? value) => value is null ? [] : [value];

    private async Task<SharpIdFactory> StartAsync(params (string Key, string Value)[] settings) =>
        await StartAdminAsync(database, await database.CreateDatabaseAsync(), settings: settings);
}

public sealed class PostgreSqlResourceIndicatorTests(PostgreSqlFixture database)
    : ResourceIndicatorTests(database);

public sealed class SqlServerResourceIndicatorTests(SqlServerFixture database)
    : ResourceIndicatorTests(database);
