using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Application.Abstractions.ClientMetadata;
using SharpId.Application.ClientMetadata;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static SharpId.Api.IntegrationTests.Infrastructure.AdminApiClient;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;

namespace SharpId.Api.IntegrationTests;

/// <summary>Clients whose client_id is the URL of their metadata document.</summary>
public abstract class ClientMetadataTests(DatabaseFixture database)
{
    private const string ClientId = "https://client.example.com/oauth/client-metadata";
    private const string Email = "ada.lovelace@example.com";
    private const string Mcp = "https://mcp.example.com/mcp";
    private const string Read = "meetings.read";
    private const string Write = "meetings.write";
    private const string AllScopes = $"openid offline_access {Read}";

    private static readonly (string Key, string Value)[] Enabled =
    [
        ("ClientMetadata:Enabled", "true"),
        ("ClientMetadata:AllowedHosts:0", FakeMetadataHost.Host),
        ("ClientMetadata:AllowedScopes:0", "openid"),
        ("ClientMetadata:AllowedScopes:1", Read),
        ("ClientMetadata:AllowedScopes:2", "email"),
        ("Bootstrap:Scopes:0:Name", Read),
        ("Bootstrap:Scopes:0:DisplayName", "Read meetings"),
        ("Bootstrap:Scopes:0:Resources:0", Mcp),
        ("Bootstrap:Scopes:1:Name", Write),
        ("Bootstrap:Scopes:1:Resources:0", Mcp),
    ];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_client_signs_a_user_in_with_nothing_but_its_metadata_document()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(
            ClientId,
            ("logo_uri", "https://client.example.com/logo.png"),
            ("client_uri", "https://client.example.com"),
            ("jwks_uri", "https://client.example.com/jwks"));
        await using var factory = await StartAsync(metadata);
        using var browser = await SignedInAsync(factory);

        var tokens = await RunFlowAsync(browser, AllScopes, Mcp);
        using var refreshed = await PostRefreshAsync(browser, ClientId, RefreshToken(tokens));

        var accessToken = await ValidateAsync(AccessToken(tokens), await JwksAsync(browser), Mcp);
        Assert.Equal([Mcp], accessToken.Audiences);
        Assert.Equal(ClientId, accessToken.GetClaim("client_id").Value);
        await ValidateAsync(tokens.GetProperty("id_token").GetString()!, await JwksAsync(browser), ClientId);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        Assert.Equal([Mcp], new JsonWebToken(AccessToken(await ReadJsonAsync(refreshed))).Audiences);

        // One fetch for the whole flow, and nothing the document points to.
        Assert.Equal([ClientId], metadata.Requests);
        using var again = await browser.GetAsync(AuthorizeUrl(AllScopes, NewPkce(), Mcp), Cancellation);
        Assert.NotNull(QueryValue(again.Headers.Location, "code"));
    }

    [Theory]
    [InlineData("https://client.example.com")]
    [InlineData("https://client.example.com/")]
    [InlineData("https://client.example.com/oauth/client-metadata?v=1")]
    [InlineData("https://client.example.com/oauth/client-metadata#v1")]
    [InlineData("https://ada@client.example.com/oauth/client-metadata")]
    [InlineData("https://client.example.com/oauth/../oauth/client-metadata")]
    [InlineData("https://CLIENT.example.com/oauth/client-metadata")]
    [InlineData("https://client.example.com:443/oauth/client-metadata")]
    [InlineData("https://client.example.com/oauth/client-metadata\nforged")]
    [InlineData("https://other.example.com/oauth/client-metadata")]
    [InlineData("https://client.example.com:8443/oauth/client-metadata")]
    public async Task A_url_that_breaks_a_rule_or_names_another_host_is_refused_without_a_fetch(string clientId)
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        await using var factory = await StartAsync(metadata);
        using var browser = factory.CreateBrowser();

        using var authorize = await browser.GetAsync(AuthorizePath(clientId, "openid", NewPkce()), Cancellation);
        using var token = await PostRefreshAsync(browser, clientId, "any");

        await AssertErrorPageAsync(authorize, Errors.InvalidClient);
        await AssertTokenErrorAsync(token, Errors.InvalidClient, HttpStatusCode.Unauthorized);
        Assert.Empty(metadata.Requests);
    }

    [Fact]
    public async Task A_url_longer_than_a_client_id_is_refused()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        await using var factory = await StartAsync(metadata);
        using var browser = factory.CreateBrowser();
        var longest = "https://client.example.com/".PadRight(100, 'a');
        metadata.Publish(longest);
        metadata.Publish(longest + "a");

        using var accepted = await browser.GetAsync(AuthorizePath(longest, "openid", NewPkce()), Cancellation);
        using var refused = await browser.GetAsync(AuthorizePath(longest + "a", "openid", NewPkce()), Cancellation);

        AssertAsksToSignIn(accepted);
        await AssertErrorPageAsync(refused, Errors.InvalidClient);
        Assert.Equal([longest], metadata.Requests);
    }

    [Fact]
    public async Task A_document_that_breaks_a_rule_is_refused_and_never_redirects()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        await using var factory = await StartAsync(metadata);
        using var browser = factory.CreateBrowser();
        (string Name, object? Value)[] broken =
        [
            ("client_id", "https://client.example.com/oauth/other"),
            ("client_name", null),
            ("client_name", "two\nlines"),
            ("client_name", new string('n', 201)),
            ("redirect_uris", null),
            ("redirect_uris", Array.Empty<string>()),
            ("redirect_uris", new[] { RedirectUri, "http://app.example.com/callback" }),
            ("redirect_uris", new[] { RedirectUri, "com.example.app:/callback" }),
            ("redirect_uris", new[] { RedirectUri + "#fragment", RedirectUri }),
            ("redirect_uris", new[] { RedirectUri, RedirectUri + "?iss=x" }),
            ("token_endpoint_auth_method", "client_secret_basic"),
            ("token_endpoint_auth_method", "private_key_jwt"),
            ("client_secret", "hush"),
            ("client_secret_expires_at", 0),
            ("grant_types", new[] { "refresh_token" }),
            ("response_types", new[] { "token" }),
        ];

        foreach (var change in broken)
        {
            metadata.Publish(ClientId, change);
            await AssertRefusedAsync(browser);
        }

        foreach (var body in new[] { "", "[]", "<html></html>" })
        {
            metadata.Answer(ClientId, 200, body);
            await AssertRefusedAsync(browser);
        }

        // Nothing of the failures is remembered.
        metadata.Publish(ClientId);
        using var accepted = await browser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);
        AssertAsksToSignIn(accepted);
    }

    [Fact]
    public async Task Redirects_other_answers_and_large_bodies_are_refused()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        await using var factory = await StartAsync(metadata);
        using var browser = factory.CreateBrowser();
        const string elsewhere = "https://client.example.com/moved";
        metadata.Publish(elsewhere);
        metadata.Answer(ClientId, context =>
        {
            context.Response.Redirect(elsewhere);

            return Task.CompletedTask;
        });
        await AssertRefusedAsync(browser);
        Assert.Equal([ClientId], metadata.Requests);

        metadata.Answer(ClientId, 404);
        await AssertRefusedAsync(browser);
        metadata.Answer(ClientId, 201, FakeMetadataHost.Document(ClientId));
        await AssertRefusedAsync(browser);

        // The padding keeps the JSON valid, and chunks leave out Content-Length.
        metadata.Answer(ClientId, 200, FakeMetadataHost.Document(ClientId).PadRight((5 * 1024) + 1));
        await AssertRefusedAsync(browser);
        metadata.Answer(ClientId, 200, FakeMetadataHost.Document(ClientId).PadRight(5 * 1024));
        using var accepted = await browser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);
        AssertAsksToSignIn(accepted);
    }

    [Fact]
    public async Task A_slow_or_failing_host_is_temporarily_unavailable()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        await using var factory = await StartAsync(metadata);
        using var browser = factory.CreateBrowser();

        foreach (var status in new[] { 429, 500, 503 })
        {
            metadata.Answer(ClientId, status);
            using var failing = await browser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);
            await AssertErrorPageAsync(failing, Errors.TemporarilyUnavailable, HttpStatusCode.ServiceUnavailable);
        }

        // Headers come at once and the body never ends, which the limit has to cover too.
        metadata.Answer(ClientId, async context =>
        {
            while (true)
            {
                await context.Response.WriteAsync(" ", context.RequestAborted);
                await context.Response.Body.FlushAsync(context.RequestAborted);
                await Task.Delay(TimeSpan.FromMilliseconds(200), context.RequestAborted);
            }
        });
        var started = TimeProvider.System.GetTimestamp();
        using var slow = await browser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);

        await AssertErrorPageAsync(slow, Errors.TemporarilyUnavailable, HttpStatusCode.ServiceUnavailable);
        Assert.InRange(TimeProvider.System.GetElapsedTime(started), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(9));
    }

    [Fact]
    public async Task The_production_guard_refuses_an_allowed_host_on_a_private_address()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        var clientId = $"https://localhost:{metadata.Port}/client";
        metadata.Publish(clientId);

        // Without Attach, so this is the client production runs.
        await using var factory = await StartAdminAsync(
            database, await database.CreateDatabaseAsync(),
            settings: [("ClientMetadata:Enabled", "true"), ("ClientMetadata:AllowedHosts:0", $"localhost:{metadata.Port}"), ("ClientMetadata:AllowedScopes:0", "openid")]);
        using var browser = factory.CreateBrowser();

        using var response = await browser.GetAsync(AuthorizePath(clientId, "openid", NewPkce()), Cancellation);

        await AssertErrorPageAsync(response, Errors.InvalidClient);
        Assert.Empty(metadata.Requests);
    }

    [Fact]
    public async Task A_native_client_may_use_any_loopback_port_but_no_other_path_or_host()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(
            ClientId, ("application_type", "native"), ("redirect_uris", new[] { "http://localhost/callback", "http://127.0.0.1/callback" }));
        await using var factory = await StartAsync(metadata);
        using var browser = await SignedInAsync(factory);

        foreach (var redirectUri in new[] { "http://localhost:3118/callback", "http://127.0.0.1:54321/callback", "http://localhost/callback" })
        {
            var pkce = NewPkce();
            using var approved = await ApproveAsync(browser, "openid", pkce, redirectUri);
            Assert.StartsWith(redirectUri + "?", approved.Headers.Location!.OriginalString, StringComparison.Ordinal);
            using var token = await RedeemAsync(browser, QueryValue(approved.Headers.Location, "code")!, pkce, redirectUri);
            Assert.Equal(HttpStatusCode.OK, token.StatusCode);
        }

        foreach (var redirectUri in new[]
        {
            "http://localhost:3118/other", "http://[::1]:3118/callback", "https://localhost:3118/callback", "http://app.example.com:3118/callback",
        })
        {
            using var refused = await browser.GetAsync(AuthorizeUrl("openid", NewPkce(), redirectUri: redirectUri), Cancellation);
            await AssertErrorPageAsync(refused, Errors.InvalidRequest);
        }
    }

    [Fact]
    public async Task A_web_client_must_use_the_exact_loopback_port()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId, ("redirect_uris", new[] { "http://localhost:3118/callback", "http://127.0.0.1/callback" }));
        await using var factory = await StartAsync(metadata);
        using var browser = factory.CreateBrowser();

        using var exact = await browser.GetAsync(AuthorizeUrl("openid", NewPkce(), redirectUri: "http://localhost:3118/callback"), Cancellation);
        using var otherPort = await browser.GetAsync(AuthorizeUrl("openid", NewPkce(), redirectUri: "http://localhost:3119/callback"), Cancellation);
        using var addedPort = await browser.GetAsync(AuthorizeUrl("openid", NewPkce(), redirectUri: "http://127.0.0.1:3118/callback"), Cancellation);

        AssertAsksToSignIn(exact);
        await AssertErrorPageAsync(otherPort, Errors.InvalidRequest);
        await AssertErrorPageAsync(addedPort, Errors.InvalidRequest);
    }

    [Fact]
    public async Task Resources_follow_the_same_rules_as_for_registered_clients()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        await using var factory = await StartAsync(metadata);
        using var browser = await SignedInAsync(factory);
        const string unknown = "https://unknown.example.com/mcp";
        var pkce = NewPkce();

        using var authorize = await browser.GetAsync(AuthorizeUrl(Read, NewPkce(), unknown), Cancellation);
        using var approved = await ApproveAsync(browser, Read, pkce, RedirectUri, Mcp);
        var code = QueryValue(approved.Headers.Location, "code")!;
        using var token = await RedeemAsync(browser, code, pkce, RedirectUri, unknown);

        await AssertErrorPageAsync(authorize, Errors.InvalidTarget);
        await AssertTokenErrorAsync(token, Errors.InvalidTarget);
    }

    [Theory]
    [InlineData("sharpid.admin")]
    [InlineData(Write)]
    [InlineData("phone")]
    [InlineData("unknown.scope")]
    public async Task Scopes_that_are_not_listed_are_refused(string scope)
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        await using var factory = await StartAsync(metadata);
        using var browser = await SignedInAsync(factory);
        var refreshToken = RefreshToken(await RunFlowAsync(browser, AllScopes));

        using var authorize = await browser.GetAsync(AuthorizeUrl("openid " + scope, NewPkce()), Cancellation);
        using var refresh = await PostTokenAsync(
            browser, ClientId, secret: null, ("grant_type", "refresh_token"), ("refresh_token", refreshToken), ("scope", "openid " + scope));
        using var worker = await PostTokenAsync(browser, ClientId, secret: null, ("grant_type", "client_credentials"), ("scope", scope));

        await AssertErrorPageAsync(authorize, Errors.InvalidScope);
        Assert.Equal(HttpStatusCode.BadRequest, refresh.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, worker.StatusCode);
    }

    [Fact]
    public async Task A_scope_removed_from_the_list_ends_grants_that_contain_it_whatever_a_refresh_names()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        var connectionString = await database.CreateDatabaseAsync();
        string refreshToken;
        string unaffected;

        await using (var before = await StartAsync(metadata, connectionString))
        {
            using var browser = await SignedInAsync(before);
            unaffected = RefreshToken(await RunFlowAsync(browser, "openid offline_access"));
            var tokens = await RunFlowAsync(browser, AllScopes + " email");
            refreshToken = RefreshToken(tokens);
            Assert.Equal(Email, IdToken(tokens).GetClaim("email").Value);
            Assert.Equal([Mcp], new JsonWebToken(AccessToken(tokens)).Audiences);
        }

        // Read and email are gone, and phone takes the place of one.
        await using (var after = await StartAsync(
            metadata, connectionString, settings: [("ClientMetadata:AllowedScopes:1", "phone"), ("ClientMetadata:AllowedScopes:2", "phone")]))
        {
            using var client = after.CreateBrowser();

            foreach (var scope in new[] { null, "openid", "offline_access", " ", "openid offline_access", Read, "email" })
            {
                using var refused = await RefreshAsync(client, refreshToken, scope);
                await AssertTokenErrorAsync(refused, Errors.InvalidGrant);
            }

            using var kept = await RefreshAsync(client, unaffected, scope: null);
            var tokens = await ReadJsonAsync(kept);
            Assert.False(IdToken(tokens).TryGetClaim("email", out _));
            Assert.Empty(new JsonWebToken(AccessToken(tokens)).Audiences);

            using var unlisted = await RefreshAsync(client, RefreshToken(tokens), "openid email");
            await AssertTokenErrorAsync(unlisted, Errors.InvalidScope);
            using var authorize = await client.GetAsync(AuthorizeUrl(Read, NewPkce()), Cancellation);
            await AssertErrorPageAsync(authorize, Errors.InvalidScope);
        }

        // The refused exchanges used up and revoked nothing.
        await using var restored = await StartAsync(metadata, connectionString);
        using var again = restored.CreateBrowser();
        using var refreshed = await RefreshAsync(again, refreshToken, scope: null);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
    }

    [Fact]
    public async Task A_scope_removed_between_the_code_and_its_exchange_ends_the_grant()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        var connectionString = await database.CreateDatabaseAsync();
        var pkce = NewPkce();
        string code;

        await using (var before = await StartAsync(metadata, connectionString))
        {
            using var browser = await SignedInAsync(before);
            using var approved = await ApproveAsync(browser, AllScopes, pkce);
            code = QueryValue(approved.Headers.Location, "code")!;
        }

        await using var after = await StartAsync(metadata, connectionString, settings: ("ClientMetadata:AllowedScopes:1", "email"));
        using var client = after.CreateBrowser();
        using var refused = await RedeemAsync(client, code, pkce, RedirectUri);

        await AssertTokenErrorAsync(refused, Errors.InvalidGrant);
    }

    [Fact]
    public async Task Registered_clients_still_need_a_permission_for_every_scope_even_one_metadata_clients_may_request()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        await using var factory = await StartAsync(metadata);
        using var client = factory.CreateBrowser();
        var admin = await AdminTokenAsync(client);
        await WriteAsync(client, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web", "openid"));
        var worker = await WriteAsync(client, HttpMethod.Post, "/api/v1/clients", admin, new
        {
            clientId = "worker",
            type = "Confidential",
            grantTypes = new[] { "client_credentials" },
            scopes = new[] { Write },
        });
        var secret = worker.GetProperty("clientSecret").GetString();

        using var authorize = await client.GetAsync(AuthorizePath("web", "openid " + Read, NewPkce()), Cancellation);
        using var token = await PostTokenAsync(client, "worker", secret, ("grant_type", "client_credentials"), ("scope", Read));
        using var allowed = await PostTokenAsync(client, "worker", secret, ("grant_type", "client_credentials"), ("scope", Write));

        const string description = "This client application is not allowed to use the specified scope.";
        Assert.Contains(description, await AssertErrorPageAsync(authorize, Errors.InvalidRequest), StringComparison.Ordinal);
        await AssertTokenErrorAsync(token, Errors.InvalidRequest);
        Assert.Equal(description, (await ReadJsonAsync(token)).GetProperty("error_description").GetString());
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task While_the_feature_is_off_urls_are_refused_and_discovery_does_not_mention_them()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        var connectionString = await database.CreateDatabaseAsync();
        string refreshToken;

        await using (var on = await StartAsync(metadata, connectionString))
        {
            using var browser = await SignedInAsync(on);
            refreshToken = RefreshToken(await RunFlowAsync(browser, AllScopes));
            Assert.True((await DiscoveryAsync(browser)).GetProperty("client_id_metadata_document_supported").GetBoolean());
        }

        var requests = metadata.Requests.Count;
        await using var off = await StartAsync(metadata, connectionString, settings: ("ClientMetadata:Enabled", "false"));
        using var client = off.CreateBrowser();
        using var authorize = await client.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);
        using var unknown = await client.GetAsync(AuthorizePath("https://client.example.com/other", "openid", NewPkce()), Cancellation);
        using var token = await PostRefreshAsync(client, ClientId, refreshToken);
        var discovery = await DiscoveryAsync(client);

        await AssertErrorPageAsync(authorize, Errors.InvalidClient);
        await AssertErrorPageAsync(unknown, Errors.InvalidClient);
        await AssertTokenErrorAsync(token, Errors.InvalidClient, HttpStatusCode.Unauthorized);
        Assert.False(discovery.TryGetProperty("client_id_metadata_document_supported", out _));
        Assert.Contains("none", Strings(discovery.GetProperty("token_endpoint_auth_methods_supported")));
        Assert.Equal(requests, metadata.Requests.Count);
    }

    [Fact]
    public async Task Removing_the_host_from_the_allowlist_stops_a_stored_client()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        var connectionString = await database.CreateDatabaseAsync();
        string refreshToken;

        await using (var before = await StartAsync(metadata, connectionString))
        {
            using var browser = await SignedInAsync(before);
            refreshToken = RefreshToken(await RunFlowAsync(browser, AllScopes));
        }

        await using var after = await StartAsync(metadata, connectionString, settings: ("ClientMetadata:AllowedHosts:0", "other.example.com"));
        using var client = after.CreateBrowser();
        using var authorize = await client.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);
        using var token = await PostRefreshAsync(client, ClientId, refreshToken);

        await AssertErrorPageAsync(authorize, Errors.InvalidClient);
        await AssertTokenErrorAsync(token, Errors.InvalidClient, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_stored_client_outlives_a_failing_host_for_a_day_and_recovers_with_it()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var start = clock.Now;
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        await using var factory = await StartAsync(metadata, clock: clock);
        using var browser = await SignedInAsync(factory);
        var tokens = await RunFlowAsync(browser, AllScopes);
        metadata.Answer(ClientId, 503);

        clock.Now = start.AddHours(23);
        using var stale = await PostRefreshAsync(browser, ClientId, RefreshToken(tokens));
        var requests = metadata.Requests.Count;
        tokens = await ReadJsonAsync(stale);
        using var throttled = await PostRefreshAsync(browser, ClientId, RefreshToken(tokens));
        Assert.Equal(requests, metadata.Requests.Count);
        tokens = await ReadJsonAsync(throttled);

        clock.Now = start.AddHours(25);
        using var expired = await PostRefreshAsync(browser, ClientId, RefreshToken(tokens));
        using var authorize = await browser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);
        await AssertTokenErrorAsync(expired, Errors.TemporarilyUnavailable, HttpStatusCode.ServiceUnavailable);
        await AssertErrorPageAsync(authorize, Errors.TemporarilyUnavailable, HttpStatusCode.ServiceUnavailable);

        metadata.Publish(ClientId);
        using var recovered = await PostRefreshAsync(browser, ClientId, RefreshToken(tokens));
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
    }

    [Fact]
    public async Task A_document_that_became_invalid_stops_a_stored_client_at_once_and_keeps_its_row()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        await using var factory = await StartAsync(metadata, clock: clock);
        using var browser = await SignedInAsync(factory);
        var refreshToken = RefreshToken(await RunFlowAsync(browser, AllScopes));
        clock.Now = clock.Now.AddMinutes(5);
        metadata.Answer(ClientId, 404);

        using var token = await PostRefreshAsync(browser, ClientId, refreshToken);
        await AssertTokenErrorAsync(token, Errors.InvalidClient, HttpStatusCode.Unauthorized);
        await AssertRefusedAsync(browser);
        Assert.Equal(1, await CountClientsAsync(factory));

        metadata.Publish(ClientId);
        using var recovered = await PostRefreshAsync(browser, ClientId, refreshToken);
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
    }

    [Fact]
    public async Task An_invalid_client_stays_stopped_on_every_replica_while_its_host_fails_and_returns_with_a_valid_document()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        var connectionString = await database.CreateDatabaseAsync();
        await using var first = await StartAsync(metadata, connectionString, clock);
        await using var second = await StartAsync(metadata, connectionString, clock);
        using var browser = await SignedInAsync(first);
        using var other = second.CreateBrowser();
        var refreshToken = RefreshToken(await RunFlowAsync(browser, AllScopes));
        clock.Now = clock.Now.AddMinutes(5);
        metadata.Answer(ClientId, 404);
        await AssertRefusedAsync(browser);
        metadata.Answer(ClientId, 503);

        foreach (var client in new[] { browser, other })
        {
            using var token = await PostRefreshAsync(client, ClientId, refreshToken);
            using var authorize = await client.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);
            await AssertTokenErrorAsync(token, Errors.TemporarilyUnavailable, HttpStatusCode.ServiceUnavailable);
            await AssertErrorPageAsync(authorize, Errors.TemporarilyUnavailable, HttpStatusCode.ServiceUnavailable);
        }

        metadata.Publish(ClientId);
        using var recovered = await PostRefreshAsync(other, ClientId, refreshToken);
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        Assert.False(await AsksForConsentAsync(browser));
    }

    [Fact]
    public async Task A_failure_older_than_the_last_validation_does_not_stop_the_client()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        await using var factory = await StartAsync(metadata);
        var store = factory.Services.GetRequiredService<IMetadataClientStore>();
        var validatedAt = DateTimeOffset.UtcNow;
        var client = new StoredMetadataClient(
            new ClientMetadataDocument("Example Assistant", [RedirectUri], IsNative: false), validatedAt, validatedAt.AddMinutes(5));
        await store.SaveAsync(ClientId, client, mayCreate: true, Cancellation);

        await store.InvalidateAsync(ClientId, validatedAt.AddSeconds(-1), Cancellation);
        Assert.False((await store.FindAsync(ClientId, Cancellation))!.IsInvalid);

        // Simultaneous failures race for the row, and none of them may throw.
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => store.InvalidateAsync(ClientId, validatedAt.AddSeconds(1), Cancellation)));
        var invalid = await store.FindAsync(ClientId, Cancellation);
        Assert.True(invalid!.IsInvalid);
        Assert.Equal(validatedAt, invalid.ValidatedAt);

        await store.SaveAsync(ClientId, client, mayCreate: false, Cancellation);
        Assert.False((await store.FindAsync(ClientId, Cancellation))!.IsInvalid);
    }

    [Fact]
    public async Task A_client_an_admin_deletes_during_a_token_endpoint_fetch_stays_deleted()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        await using var factory = await StartAsync(metadata, clock: clock);
        using var browser = await SignedInAsync(factory);
        var refreshToken = RefreshToken(await RunFlowAsync(browser, AllScopes));
        var admin = await AdminTokenAsync(browser);
        clock.Now = clock.Now.AddMinutes(5);
        var fetching = new TaskCompletionSource();
        var deleted = new TaskCompletionSource();
        metadata.Answer(ClientId, async context =>
        {
            fetching.TrySetResult();
            await deleted.Task.WaitAsync(TimeSpan.FromSeconds(4), context.RequestAborted);
            await context.Response.WriteAsync(FakeMetadataHost.Document(ClientId));
        });

        var refresh = PostRefreshAsync(browser, ClientId, refreshToken);
        await fetching.Task.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
        await WriteAsync(browser, HttpMethod.Delete, "/api/v1/clients/" + Uri.EscapeDataString(ClientId), admin);
        deleted.SetResult();
        using var response = await refresh;

        await AssertTokenErrorAsync(response, Errors.InvalidClient, HttpStatusCode.Unauthorized);
        Assert.Equal(0, await CountClientsAsync(factory));
    }

    [Fact]
    public async Task Freshness_follows_the_cache_headers()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Answer(ClientId, 200, FakeMetadataHost.Document(ClientId), cacheControl: "public, max-age=3600");
        await using var factory = await StartAsync(metadata, clock: clock);
        using var browser = factory.CreateBrowser();

        foreach (var (minutes, fetches) in new[] { (0, 1), (59, 1), (1, 2) })
        {
            clock.Now = clock.Now.AddMinutes(minutes);
            using var response = await browser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);
            AssertAsksToSignIn(response);
            Assert.Equal(fetches, metadata.Requests.Count);
        }
    }

    [Fact]
    public async Task Changed_redirect_uris_ask_for_consent_again_while_earlier_refresh_tokens_keep_working()
    {
        const string added = "https://app.example.com/new-callback";
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        await using var factory = await StartAsync(metadata, clock: clock);
        using var browser = await SignedInAsync(factory);
        var tokens = await RunFlowAsync(browser, AllScopes);

        // A new name alone keeps the consent.
        clock.Now = clock.Now.AddMinutes(5);
        metadata.Publish(ClientId, ("client_name", "Renamed Assistant"));
        Assert.False(await AsksForConsentAsync(browser));

        clock.Now = clock.Now.AddMinutes(5);
        metadata.Publish(ClientId, ("client_name", "Renamed Assistant"), ("redirect_uris", new[] { RedirectUri, added }));
        using var refreshed = await PostRefreshAsync(browser, ClientId, RefreshToken(tokens));
        var page = await browser.GetStringAsync(AuthorizeUrl(AllScopes, NewPkce()), Cancellation);
        using var accepted = await SubmitAsync(browser, page, "/connect/authorize", "submit.accept");
        using var refreshedAgain = await PostRefreshAsync(browser, ClientId, RefreshToken(await ReadJsonAsync(refreshed)));

        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        Assert.Contains("Renamed Assistant", page, StringComparison.Ordinal);
        Assert.NotNull(QueryValue(accepted.Headers.Location, "code"));
        Assert.Equal(HttpStatusCode.OK, refreshedAgain.StatusCode);
        Assert.False(await AsksForConsentAsync(browser));

        // The list decides, not its order.
        clock.Now = clock.Now.AddMinutes(5);
        metadata.Publish(ClientId, ("redirect_uris", new[] { added, RedirectUri }));
        Assert.False(await AsksForConsentAsync(browser));

        // A removed redirect URI stops working with the same fetch.
        clock.Now = clock.Now.AddMinutes(5);
        metadata.Publish(ClientId, ("redirect_uris", new[] { added }));
        using var removed = await browser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);
        await AssertErrorPageAsync(removed, Errors.InvalidRequest);
    }

    [Fact]
    public async Task Simultaneous_first_requests_on_two_replicas_all_succeed_with_one_client()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        var bothFetching = new TaskCompletionSource();
        var fetches = 0;
        metadata.Answer(ClientId, async context =>
        {
            // Held until both replicas are past their lookup, so both of them try to create the client.
            if (Interlocked.Increment(ref fetches) == 2)
            {
                bothFetching.SetResult();
            }

            await bothFetching.Task.WaitAsync(TimeSpan.FromSeconds(4), context.RequestAborted);
            await context.Response.WriteAsync(FakeMetadataHost.Document(ClientId));
        });
        var connectionString = await database.CreateDatabaseAsync();
        await using var first = await StartAsync(metadata, connectionString);
        await using var second = await StartAsync(metadata, connectionString);
        using var firstBrowser = first.CreateBrowser();
        using var secondBrowser = second.CreateBrowser();

        var responses = await Task.WhenAll(new[] { firstBrowser, secondBrowser, firstBrowser, secondBrowser }
            .Select(browser => browser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation)));

        Assert.All(responses, AssertAsksToSignIn);
        Assert.Equal(2, fetches);
        Assert.Equal(1, await CountClientsAsync(first));
        Array.ForEach(responses, response => response.Dispose());
    }

    [Fact]
    public async Task Simultaneous_refetches_on_two_replicas_all_succeed()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        var connectionString = await database.CreateDatabaseAsync();
        await using var first = await StartAsync(metadata, connectionString, clock);
        await using var second = await StartAsync(metadata, connectionString, clock);
        using var firstBrowser = first.CreateBrowser();
        using var secondBrowser = second.CreateBrowser();
        (await firstBrowser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation)).Dispose();

        for (var round = 0; round < 5; round++)
        {
            clock.Now = clock.Now.AddMinutes(5);
            var responses = await Task.WhenAll(new[] { firstBrowser, secondBrowser }
                .Select(browser => browser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation)));

            Assert.All(responses, AssertAsksToSignIn);
            Array.ForEach(responses, response => response.Dispose());
        }
    }

    [Fact]
    public async Task The_token_endpoint_never_fetches_for_an_unknown_client()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        await using var factory = await StartAsync(metadata);
        using var client = factory.CreateBrowser();

        using var response = await PostRefreshAsync(client, ClientId, "any");

        await AssertTokenErrorAsync(response, Errors.InvalidClient, HttpStatusCode.Unauthorized);
        Assert.Empty(metadata.Requests);
        Assert.Equal(0, await CountClientsAsync(factory));
    }

    [Fact]
    public async Task Fetches_are_limited_per_address_and_clients_with_a_usable_copy_never_count()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        await using var factory = await StartAsync(
            metadata,
            configureServices: services => services.AddSingleton<IStartupFilter>(new FixedRemoteAddress(IPAddress.Parse("198.51.100.7"))),
            settings: [("RateLimiting:Enabled", "true"), ("RateLimiting:ClientMetadata:PermitLimit", "2"), ("RateLimiting:ClientMetadata:Window", "00:10:00")]);
        using var browser = factory.CreateBrowser();

        for (var request = 0; request < 5; request++)
        {
            using var stored = await browser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);
            AssertAsksToSignIn(stored);
            using var notAllowed = await browser.GetAsync(AuthorizePath("https://other.example.com/a", "openid", NewPkce()), Cancellation);
            await AssertErrorPageAsync(notAllowed, Errors.InvalidClient);
        }

        using var second = await browser.GetAsync(AuthorizePath("https://client.example.com/b", "openid", NewPkce()), Cancellation);
        using var limited = await browser.GetAsync(AuthorizePath("https://client.example.com/c", "openid", NewPkce()), Cancellation);
        using var storedAfterwards = await browser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);

        await AssertErrorPageAsync(second, Errors.InvalidClient);
        await AssertErrorPageAsync(limited, Errors.TemporarilyUnavailable, HttpStatusCode.TooManyRequests);
        Assert.Equal("600", Assert.Single(limited.Headers.GetValues("Retry-After")));
        AssertAsksToSignIn(storedAfterwards);
        Assert.Equal([ClientId, "https://client.example.com/b"], metadata.Requests);
    }

    [Fact]
    public async Task Fetches_for_a_stored_client_that_became_invalid_are_limited()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        await using var factory = await StartAsync(
            metadata,
            clock: clock,
            configureServices: services => services.AddSingleton<IStartupFilter>(new FixedRemoteAddress(IPAddress.Parse("198.51.100.7"))),
            settings: [("RateLimiting:Enabled", "true"), ("RateLimiting:ClientMetadata:PermitLimit", "3"), ("RateLimiting:ClientMetadata:Window", "00:10:00")]);
        using var browser = factory.CreateBrowser();
        using var valid = await browser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);
        AssertAsksToSignIn(valid);
        clock.Now = clock.Now.AddMinutes(5);
        metadata.Answer(ClientId, 404);

        // The first refetch still had a usable copy, and the next two use up the permits.
        for (var request = 0; request < 3; request++)
        {
            await AssertRefusedAsync(browser);
        }

        using var limited = await browser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);

        await AssertErrorPageAsync(limited, Errors.TemporarilyUnavailable, HttpStatusCode.TooManyRequests);
        Assert.Equal(4, metadata.Requests.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_admin_api_lists_reads_and_deletes_metadata_clients_but_does_not_change_them(bool kestrel)
    {
        // The second URL escapes a slash itself, which must not be confused with the first one. Only Kestrel keeps the raw
        // path that tells them apart.
        const string plain = "https://client.example.com/a/b";
        const string escaped = "https://client.example.com/a%2Fb";
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(plain);
        metadata.Publish(escaped);
        string[] clientIds = kestrel ? [plain, escaped] : [plain];

        // Kestrel serves plain HTTP here, and both servers have their own way to read a path.
        await using var factory = await StartAsync(
            metadata, settings: [("Server:RequireHttps", "false"), ("Server:Issuer", "http://localhost")], kestrel: kestrel);
        using var client = kestrel
            ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { BaseAddress = factory.ClientOptions.BaseAddress }
            : factory.CreateBrowser();
        var admin = await AdminTokenAsync(client);
        await WriteAsync(client, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web", "openid"));

        foreach (var clientId in clientIds)
        {
            using var authorize = await client.GetAsync(AuthorizePath(clientId, "openid", NewPkce()), Cancellation);
            Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        }

        var listed = (await GetJsonAsync(client, admin, "/api/v1/clients")).GetProperty("items").EnumerateArray()
            .ToDictionary(item => item.GetProperty("clientId").GetString()!, item => item.GetProperty("metadataClient").GetBoolean());
        Assert.Equal(
            new Dictionary<string, bool>(clientIds.Select(id => KeyValuePair.Create(id, true))) { ["web"] = false, [AdminClientId] = false },
            listed);

        foreach (var clientId in clientIds)
        {
            var path = "/api/v1/clients/" + Uri.EscapeDataString(clientId);
            var read = await GetJsonAsync(client, admin, path);
            Assert.Equal(clientId, read.GetProperty("clientId").GetString());
            Assert.Equal("Public", read.GetProperty("type").GetString());
            Assert.Equal("Explicit", read.GetProperty("consentType").GetString());
            Assert.Equal([RedirectUri], Strings(read.GetProperty("redirectUris")));
            Assert.Empty(Strings(read.GetProperty("scopes")));

            using var update = await SendAsync(client, HttpMethod.Put, path, admin, WebClient(clientId, "openid"));
            using var secret = await SendAsync(client, HttpMethod.Post, path + "/secret", admin);
            await AssertProblemAsync(update, HttpStatusCode.Conflict, "client.metadata_client", "clientId");
            await AssertProblemAsync(secret, HttpStatusCode.Conflict, "client.metadata_client", "clientId");
        }

        if (kestrel)
        {
            // Encoded twice the ID is another one, which nobody has.
            foreach (var method in new[] { HttpMethod.Get, HttpMethod.Delete })
            {
                using var twice = await SendAsync(client, method, "/api/v1/clients/https:%252F%252Fclient.example.com%252Fa%252Fb", admin);
                await AssertProblemAsync(twice, HttpStatusCode.NotFound, "client.not_found", null);
            }
        }

        // The form with a plain colon, as in the documentation, names the same client.
        await WriteAsync(client, HttpMethod.Delete, "/api/v1/clients/https:%2f%2Fclient.example.com%2Fa%2Fb", admin);
        using var gone = await SendAsync(client, HttpMethod.Get, "/api/v1/clients/" + Uri.EscapeDataString(plain), admin);
        await AssertProblemAsync(gone, HttpStatusCode.NotFound, "client.not_found", null);
        Assert.Equal(clientIds.Length - 1, await CountClientsAsync(client));
        Assert.Equal("web", (await GetJsonAsync(client, admin, "/api/v1/clients/web")).GetProperty("clientId").GetString());
        using var odd = await SendAsync(client, HttpMethod.Get, "/api/v1/clients/we%2Fb", admin);
        await AssertProblemAsync(odd, HttpStatusCode.NotFound, "client.not_found", null);
        using var created = await SendAsync(client, HttpMethod.Post, "/api/v1/clients", admin, WebClient(plain, "openid"));
        await AssertProblemAsync(created, HttpStatusCode.BadRequest, "client.invalid", "clientId");
    }

    [Fact]
    public async Task A_deleted_client_loses_its_tokens_and_returns_with_the_next_sign_in()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        await using var factory = await StartAsync(metadata);
        using var browser = await SignedInAsync(factory);
        var refreshToken = RefreshToken(await RunFlowAsync(browser, AllScopes));

        await WriteAsync(browser, HttpMethod.Delete, "/api/v1/clients/" + Uri.EscapeDataString(ClientId), await AdminTokenAsync(browser));
        using var refused = await PostRefreshAsync(browser, ClientId, refreshToken);
        var asksAgain = await AsksForConsentAsync(browser);

        await AssertTokenErrorAsync(refused, Errors.InvalidClient, HttpStatusCode.Unauthorized);
        Assert.True(asksAgain);
        Assert.Equal(1, await CountClientsAsync(factory));
    }

    [Fact]
    public async Task Metadata_clients_do_not_keep_a_scope_from_being_deleted()
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId);
        await using var factory = await StartAsync(metadata);
        using var browser = await SignedInAsync(factory);
        await RunFlowAsync(browser, AllScopes);

        await WriteAsync(browser, HttpMethod.Delete, "/api/v1/scopes/" + Read, await AdminTokenAsync(browser));
        using var authorize = await browser.GetAsync(AuthorizeUrl(Read, NewPkce()), Cancellation);

        await AssertErrorPageAsync(authorize, Errors.InvalidScope);
    }

    [Theory]
    [InlineData("en", "nobody has checked it", "Any program on this computer")]
    [InlineData("tr", "doğrulanmamıştır", "herhangi bir program")]
    public async Task The_consent_page_shows_the_hosts_and_warns_when_every_redirect_is_loopback(string language, string claim, string warning)
    {
        const string name = "<b>Example</b> & Co";
        const string native = "https://client.example.com/native";
        await using var metadata = await FakeMetadataHost.StartAsync();
        metadata.Publish(ClientId, ("client_name", name), ("redirect_uris", new[] { RedirectUri, "http://localhost/callback" }));
        metadata.Publish(native, ("application_type", "native"), ("redirect_uris", new[] { "http://localhost/callback", "http://127.0.0.1/callback" }));
        await using var factory = await StartAsync(metadata);
        using var browser = await SignedInAsync(factory);
        await WriteAsync(browser, HttpMethod.Post, "/api/v1/clients", await AdminTokenAsync(browser), WebClient("web", "openid"));
        browser.DefaultRequestHeaders.Add("Accept-Language", language);

        var web = await ReadPageAsync(browser, AuthorizeUrl($"openid {Read}", NewPkce()));
        var loopback = await ReadPageAsync(browser, AuthorizePath(native, "openid", NewPkce(), ("redirect_uri", "http://localhost:3118/callback")));
        var registered = await ReadPageAsync(browser, AuthorizePath("web", "openid", NewPkce()));

        Assert.Contains("&lt;b&gt;Example&lt;/b&gt; &amp; Co", web, StringComparison.Ordinal);
        Assert.Contains($"“{name}”", WebUtility.HtmlDecode(web), StringComparison.Ordinal);
        Assert.DoesNotContain(name, web, StringComparison.Ordinal);
        Assert.Contains("<strong>client.example.com</strong>", web, StringComparison.Ordinal);
        Assert.Contains("<strong>app.example.com</strong>", web, StringComparison.Ordinal);
        Assert.Contains("Read meetings", web, StringComparison.Ordinal);
        Assert.Contains(claim, WebUtility.HtmlDecode(web), StringComparison.Ordinal);
        Assert.DoesNotContain(warning, WebUtility.HtmlDecode(web), StringComparison.Ordinal);
        Assert.Contains("<strong>localhost</strong>", loopback, StringComparison.Ordinal);
        Assert.Contains(warning, WebUtility.HtmlDecode(loopback), StringComparison.Ordinal);
        Assert.DoesNotContain(claim, WebUtility.HtmlDecode(registered), StringComparison.Ordinal);
        Assert.DoesNotContain("<strong>", registered, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en", "This sign-in request cannot continue")]
    [InlineData("tr", "Bu oturum açma isteği sürdürülemiyor")]
    public async Task Errors_that_cannot_redirect_are_a_localized_page_for_every_client(string language, string heading)
    {
        await using var metadata = await FakeMetadataHost.StartAsync();
        await using var factory = await StartAsync(metadata, settings: ("Branding:Name", "Example <ID>"));
        using var browser = factory.CreateBrowser();
        await WriteAsync(browser, HttpMethod.Post, "/api/v1/clients", await AdminTokenAsync(browser), WebClient("web", "openid"));
        browser.DefaultRequestHeaders.Add("Accept-Language", language);

        foreach (var (path, error) in new[]
        {
            (AuthorizePath("nobody", "openid", NewPkce()), Errors.InvalidRequest),
            (AuthorizePath("web", "openid", NewPkce(), ("redirect_uri", "https://evil.example/callback")), Errors.InvalidRequest),
            (AuthorizePath("web", "openid <script>alert(1)</script>", NewPkce()), Errors.InvalidScope),
            (AuthorizePath(ClientId, "openid", NewPkce()), Errors.InvalidClient),
        })
        {
            using var response = await browser.GetAsync(path, Cancellation);
            var page = await AssertErrorPageAsync(response, error);

            Assert.Contains($"<h1>{heading}</h1>", WebUtility.HtmlDecode(page), StringComparison.Ordinal);
            Assert.Contains($"<html lang=\"{language}\">", page, StringComparison.Ordinal);
            Assert.Contains("/css/site.css", page, StringComparison.Ordinal);
            Assert.DoesNotContain("<script>", page, StringComparison.Ordinal);
            Assert.Equal([language], response.Content.Headers.ContentLanguage);
            Assert.Contains("Accept-Language", response.Headers.Vary);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Empty(response.Headers.WwwAuthenticate);
        }

        using var redirected = await browser.GetAsync(AuthorizePath("web", "openid", NewPkce(), ("prompt", "none")), Cancellation);
        Assert.Equal(Errors.LoginRequired, QueryValue(redirected.Headers.Location, "error"));
    }

    private static string AuthorizeUrl(string scope, Pkce pkce, string? resource = null, string redirectUri = RedirectUri)
    {
        var path = AuthorizePath(ClientId, scope, pkce, ("redirect_uri", redirectUri));

        return resource is null ? path : QueryHelpers.AddQueryString(path, "resource", resource);
    }

    private static async Task<HttpResponseMessage> ApproveAsync(
        HttpClient browser, string scope, Pkce pkce, string redirectUri = RedirectUri, string? resource = null)
    {
        var response = await browser.GetAsync(AuthorizeUrl(scope, pkce, resource, redirectUri), Cancellation);

        if (response.StatusCode == HttpStatusCode.Redirect)
        {
            return response;
        }

        using var page = response;
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);

        return await SubmitAsync(browser, await page.Content.ReadAsStringAsync(Cancellation), "/connect/authorize", "submit.accept");
    }

    private static async Task<JsonElement> RunFlowAsync(HttpClient browser, string scope, string? resource = null)
    {
        var pkce = NewPkce();
        using var approved = await ApproveAsync(browser, scope, pkce, RedirectUri, resource);
        using var response = await RedeemAsync(browser, QueryValue(approved.Headers.Location, "code")!, pkce, RedirectUri, resource);
        var body = await ReadJsonAsync(response);

        Assert.True(response.IsSuccessStatusCode, body.ToString());

        return body;
    }

    private static Task<HttpResponseMessage> RedeemAsync(HttpClient client, string code, Pkce pkce, string redirectUri, string? resource = null)
    {
        (string, string)[] fields =
            [("grant_type", "authorization_code"), ("code", code), ("redirect_uri", redirectUri), ("code_verifier", pkce.Verifier)];

        return PostTokenAsync(client, ClientId, secret: null, resource is null ? fields : [.. fields, ("resource", resource)]);
    }

    private static async Task<bool> AsksForConsentAsync(HttpClient browser)
    {
        using var response = await browser.GetAsync(AuthorizeUrl(AllScopes, NewPkce()), Cancellation);

        if (response.StatusCode == HttpStatusCode.Redirect)
        {
            Assert.NotNull(QueryValue(response.Headers.Location, "code"));

            return false;
        }

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return true;
    }

    private static async Task AssertRefusedAsync(HttpClient browser)
    {
        using var response = await browser.GetAsync(AuthorizeUrl("openid", NewPkce()), Cancellation);

        await AssertErrorPageAsync(response, Errors.InvalidClient);
    }

    private static async Task AssertTokenErrorAsync(HttpResponseMessage response, string error, HttpStatusCode status = HttpStatusCode.BadRequest)
    {
        Assert.Equal(error, (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(status, response.StatusCode);
    }

    /// <summary>The client was accepted, so the visitor without a session goes to the login page.</summary>
    private static void AssertAsksToSignIn(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/account/login", response.Headers.Location!.AbsolutePath);
    }

    private static async Task<string> ReadPageAsync(HttpClient browser, string path)
    {
        using var response = await browser.GetAsync(path, Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return await response.Content.ReadAsStringAsync(Cancellation);
    }

    private static async Task<JsonElement> DiscoveryAsync(HttpClient client) =>
        JsonDocument.Parse(await client.GetStringAsync("/.well-known/openid-configuration", Cancellation)).RootElement;

    private static async Task<int> CountClientsAsync(SharpIdFactory factory)
    {
        using var client = factory.CreateBrowser();

        return await CountClientsAsync(client);
    }

    private static async Task<int> CountClientsAsync(HttpClient client)
    {
        var clients = await GetJsonAsync(client, await AdminTokenAsync(client), "/api/v1/clients");

        return clients.GetProperty("items").EnumerateArray().Count(item => item.GetProperty("metadataClient").GetBoolean());
    }

    private static async Task<HttpClient> SignedInAsync(SharpIdFactory factory)
    {
        var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();

        return browser;
    }

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken, string? scope)
    {
        (string, string)[] fields = [("grant_type", "refresh_token"), ("refresh_token", refreshToken)];

        return PostTokenAsync(client, ClientId, secret: null, scope is null ? fields : [.. fields, ("scope", scope)]);
    }

    private static JsonWebToken IdToken(JsonElement tokens) => new(tokens.GetProperty("id_token").GetString()!);

    private static string AccessToken(JsonElement tokens) => tokens.GetProperty("access_token").GetString()!;

    private static string RefreshToken(JsonElement tokens) => tokens.GetProperty("refresh_token").GetString()!;

    private async Task<SharpIdFactory> StartAsync(
        FakeMetadataHost metadata,
        string? connectionString = null,
        ManualTimeProvider? clock = null,
        Action<IServiceCollection>? configureServices = null,
        bool kestrel = false,
        params (string Key, string Value)[] settings)
    {
        var factory = CreateAdminFactory(
            database,
            connectionString ?? await database.CreateDatabaseAsync(),
            AdminSecret,
            services =>
            {
                metadata.Attach(services);
                configureServices?.Invoke(services);

                if (clock is not null)
                {
                    services.AddSingleton<TimeProvider>(clock);
                }
            },
            [.. Enabled, .. settings]);

        if (kestrel)
        {
            factory.UseKestrel(0);
        }

        factory.CreateClient().Dispose();
        await factory.Services.GetRequiredService<SharpId.Infrastructure.OpenIdConnect.ServerKeyRing>().WhenLoaded
            .WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

        return factory;
    }
}

public sealed class PostgreSqlClientMetadataTests(PostgreSqlFixture database)
    : ClientMetadataTests(database);

public sealed class SqlServerClientMetadataTests(SqlServerFixture database)
    : ClientMetadataTests(database);
