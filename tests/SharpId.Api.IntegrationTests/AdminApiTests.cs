using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using OpenIddict.Abstractions;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Clients;
using SharpId.Application.Common;
using SharpId.Infrastructure.OpenIdConnect;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;

namespace SharpId.Api.IntegrationTests;

public abstract class AdminApiTests(DatabaseFixture database)
{
    private const string AdminClientId = "sharpid-admin";
    private const string AdminScope = "sharpid.admin";
    private const string AdminSecret = "admin-secret-for-tests-0123456789abcdef";
    private const string OtherAdminSecret = "another-admin-secret-0123456789abcdef";
    private const string WorkerSecret = "worker-secret-for-tests-0123456789abcd";
    private const string Email = "grace.hopper@example.com";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_the_admin_secret_the_admin_api_is_not_found_and_the_rest_runs()
    {
        await using var factory = await StartAsync(await database.CreateDatabaseAsync(), adminSecret: null);
        using var client = factory.CreateBrowser();

        using var api = await client.GetAsync("/api/v1/clients", Cancellation);
        using var discovery = await client.GetAsync("/.well-known/openid-configuration", Cancellation);
        using var token = await PostTokenAsync(client, AdminClientId, AdminSecret, ("grant_type", "client_credentials"), ("scope", AdminScope));

        await AssertProblemAsync(api, HttpStatusCode.NotFound, "request.not_found", field: null);
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        Assert.False(token.IsSuccessStatusCode);
    }

    [Fact]
    public async Task The_admin_client_gets_a_token_for_the_admin_api_that_lists_it()
    {
        await using var factory = await StartAsync(await database.CreateDatabaseAsync());
        using var client = factory.CreateBrowser();
        var token = await AdminTokenAsync(client);

        var claims = await ValidateAsync(token, await JwksAsync(client), audience: "sharpid");
        var clients = await GetJsonAsync(client, token, "/api/v1/clients");

        Assert.Equal(AdminClientId, claims.Subject);
        Assert.Equal(["sharpid"], claims.Audiences);
        Assert.Equal(1, clients.GetProperty("total").GetInt32());
        var admin = clients.GetProperty("items")[0];
        Assert.Equal(AdminClientId, admin.GetProperty("clientId").GetString());
        Assert.Equal("Confidential", admin.GetProperty("type").GetString());
        Assert.Equal(["client_credentials"], Strings(admin.GetProperty("grantTypes")));
        Assert.Equal([AdminScope], Strings(admin.GetProperty("scopes")));
    }

    [Fact]
    public async Task The_admin_api_rejects_missing_tokens_other_audiences_and_tokens_without_the_admin_scope()
    {
        await using var factory = await StartAsync(await database.CreateDatabaseAsync());
        using var client = factory.CreateBrowser();
        var admin = await AdminTokenAsync(client);
        await CreateScopeAsync(client, admin, "orders.read", "orders-api");
        var secret = await CreateWorkerAsync(client, admin, "worker", "orders.read");
        await CreateScopeWithAdminResourceAsync(factory, "metrics.read");
        await GrantScopeAsync(factory, "worker", "metrics.read");

        using var anonymous = await client.GetAsync("/api/v1/clients", Cancellation);
        using var otherAudience = await SendAsync(client, HttpMethod.Get, "/api/v1/clients", await TokenAsync(client, "worker", secret, "orders.read"));
        using var withoutScope = await SendAsync(client, HttpMethod.Get, "/api/v1/clients", await TokenAsync(client, "worker", secret, "metrics.read"));

        await AssertProblemAsync(anonymous, HttpStatusCode.Unauthorized, "request.unauthenticated", field: null);
        await AssertProblemAsync(otherAudience, HttpStatusCode.Unauthorized, "request.unauthenticated", field: null);
        await AssertProblemAsync(withoutScope, HttpStatusCode.Forbidden, "request.forbidden", field: null);
    }

    [Fact]
    public async Task Changing_the_admin_secret_rotates_it_on_the_next_start()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await (await StartAsync(connectionString)).DisposeAsync();

        await using var factory = await StartAsync(connectionString, OtherAdminSecret);
        using var client = factory.CreateBrowser();
        using var old = await PostTokenAsync(client, AdminClientId, AdminSecret, ("grant_type", "client_credentials"), ("scope", AdminScope));

        Assert.Equal(HttpStatusCode.Unauthorized, old.StatusCode);
        Assert.NotEmpty(await AdminTokenAsync(client, OtherAdminSecret));
    }

    [Fact]
    public async Task Declared_clients_and_scopes_are_created_once_and_api_changes_survive_a_restart()
    {
        var connectionString = await database.CreateDatabaseAsync();
        (string, string)[] declared =
        [
            ("Bootstrap:Scopes:0:Name", "orders.read"),
            ("Bootstrap:Scopes:0:Resources:0", "orders-api"),
            ("Bootstrap:Clients:0:ClientId", "worker"),
            ("Bootstrap:Clients:0:ClientSecret", WorkerSecret),
            ("Bootstrap:Clients:0:Type", "Confidential"),
            ("Bootstrap:Clients:0:DisplayName", "Declared worker"),
            ("Bootstrap:Clients:0:GrantTypes:0", "client_credentials"),
            ("Bootstrap:Clients:0:Scopes:0", "orders.read"),
        ];

        await using (var first = await StartAsync(connectionString, AdminSecret, declared))
        {
            using var client = first.CreateBrowser();
            var admin = await AdminTokenAsync(client);
            using var update = await SendAsync(client, HttpMethod.Put, "/api/v1/clients/worker", admin, Worker("worker", "orders.read") with { DisplayName = "Renamed worker" });
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        }

        await using var second = await StartAsync(connectionString, AdminSecret, declared);
        using var restarted = second.CreateBrowser();
        var worker = await GetJsonAsync(restarted, await AdminTokenAsync(restarted), "/api/v1/clients/worker");
        var claims = await ValidateAsync(await TokenAsync(restarted, "worker", WorkerSecret, "orders.read"), await JwksAsync(restarted), "orders-api");

        Assert.Equal("Renamed worker", worker.GetProperty("displayName").GetString());
        Assert.Equal(["orders-api"], claims.Audiences);
    }

    [Fact]
    public async Task Replicas_bootstrapping_together_create_the_admin_client_once()
    {
        var connectionString = await database.CreateDatabaseAsync();
        var factories = Enumerable.Range(0, 3).Select(_ => CreateFactory(connectionString, AdminSecret)).ToList();

        try
        {
            await Task.WhenAll(factories.Select(factory => Task.Run(() => factory.CreateClient().Dispose(), Cancellation)));

            var count = await database.ScalarAsync<int>(
                connectionString,
                $"SELECT COUNT(*) FROM {database.Quote("OpenIddictApplications")} WHERE {database.Quote("ClientId")} = '{AdminClientId}'");
            Assert.Equal(1, count);
        }
        finally
        {
            foreach (var factory in factories)
            {
                await factory.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task An_invalid_declared_client_stops_startup()
    {
        using var api = ApiProcess.Start(
            "http://127.0.0.1:0",
            ("Database__Provider", database.Provider.ToString()),
            ("Database__ConnectionString", await database.CreateDatabaseAsync()),
            ("Encryption__MasterSecret", TestSecrets.MasterSecret),
            ("Server__Issuer", "https://auth.example.com"),
            ("Logging__Database__Enabled", "false"),
            ("Bootstrap__Clients__0__ClientId", "web"),
            ("Bootstrap__Clients__0__Type", "Public"),
            ("Bootstrap__Clients__0__GrantTypes__0", "authorization_code"));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));

        await api.WaitForExitAsync(timeout.Token);

        Assert.Equal(1, api.ExitCode);
        Assert.Contains("Bootstrap:Clients:0:RedirectUris The authorization code grant needs a redirect URI.", api.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_confidential_client_is_created_with_a_secret_shown_once_that_rotates()
    {
        await using var factory = await StartAsync(await database.CreateDatabaseAsync());
        using var client = factory.CreateBrowser();
        var admin = await AdminTokenAsync(client);
        await CreateScopeAsync(client, admin, "orders.read", "orders-api");

        using var created = await SendAsync(client, HttpMethod.Post, "/api/v1/clients", admin, Worker("worker", "orders.read"));
        var body = await ReadJsonAsync(created);
        var secret = body.GetProperty("clientSecret").GetString()!;
        var stored = await GetJsonAsync(client, admin, "/api/v1/clients/worker");
        using var rotated = await SendAsync(client, HttpMethod.Post, "/api/v1/clients/worker/secret", admin);
        var newSecret = (await ReadJsonAsync(rotated)).GetProperty("clientSecret").GetString()!;
        using var withOldSecret = await PostTokenAsync(client, "worker", secret, ("grant_type", "client_credentials"), ("scope", "orders.read"));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("/api/v1/clients/worker", created.Headers.Location?.AbsolutePath);
        Assert.False(stored.TryGetProperty("clientSecret", out _));
        Assert.Equal(HttpStatusCode.Unauthorized, withOldSecret.StatusCode);
        Assert.NotEmpty(await TokenAsync(client, "worker", newSecret, "orders.read"));
    }

    [Fact]
    public async Task A_public_client_signs_users_in_and_its_access_tokens_carry_the_resources_of_the_granted_scopes()
    {
        await using var factory = await StartAsync(await database.CreateDatabaseAsync());
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        await CreateScopeAsync(browser, admin, "orders.read", "orders-api");
        using var created = await SendAsync(browser, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web", "openid", "orders.read"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await ReadJsonAsync(created)).GetProperty("clientSecret").ValueKind);
        (await RegisterAsync(browser, Email)).Dispose();
        var jwks = await JwksAsync(browser);

        var withResource = await ValidateAsync(await SignInAsync(browser, "web", "openid orders.read"), jwks, "orders-api");
        var withoutResource = await ValidateAsync(await SignInAsync(browser, "web", "openid"), jwks, audience: null);

        Assert.Equal(["orders-api"], withResource.Audiences);
        Assert.False(withoutResource.TryGetPayloadValue<object>("aud", out _));
    }

    [Fact]
    public async Task The_admin_scope_is_refused_in_the_authorization_code_flow()
    {
        await using var factory = await StartAsync(await database.CreateDatabaseAsync());
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        (await SendAsync(browser, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web", "openid"))).Dispose();

        using var response = await browser.GetAsync(AuthorizePath("web", "openid sharpid.admin", NewPkce()), Cancellation);

        // OpenIddict answers request validation errors itself rather than redirecting them.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("invalid_scope", await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Client_endpoints_answer_problem_details_for_invalid_missing_duplicate_and_reserved_clients()
    {
        await using var factory = await StartAsync(await database.CreateDatabaseAsync());
        using var client = factory.CreateBrowser();
        var admin = await AdminTokenAsync(client);
        (await SendAsync(client, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web", "openid"))).Dispose();

        using var invalid = await SendAsync(client, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web2", "openid") with { RedirectUris = ["http://app.example.com/cb"] });
        using var duplicate = await SendAsync(client, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web", "openid"));
        using var missing = await SendAsync(client, HttpMethod.Get, "/api/v1/clients/nobody", admin);
        using var reserved = await SendAsync(client, HttpMethod.Delete, "/api/v1/clients/sharpid-admin", admin);
        using var malformed = await SendAsync(client, HttpMethod.Post, "/api/v1/clients", admin, new { clientId = "web3", type = "Secretive" });
        using var adminScope = await SendAsync(client, HttpMethod.Post, "/api/v1/clients", admin, Worker("thief", AdminScope));

        await AssertProblemAsync(invalid, HttpStatusCode.BadRequest, "client.invalid", "redirectUris[0]");
        await AssertProblemAsync(duplicate, HttpStatusCode.Conflict, "client.exists", "clientId");
        await AssertProblemAsync(missing, HttpStatusCode.NotFound, "client.not_found", field: null);
        await AssertProblemAsync(reserved, HttpStatusCode.BadRequest, "client.reserved", "clientId");
        await AssertProblemAsync(malformed, HttpStatusCode.BadRequest, "request.invalid", field: null);
        await AssertProblemAsync(adminScope, HttpStatusCode.BadRequest, "client.reserved", "scopes[0]");
    }

    [Fact]
    public async Task A_client_is_replaced_listed_and_deleted_with_its_tokens()
    {
        await using var factory = await StartAsync(await database.CreateDatabaseAsync());
        using var client = factory.CreateBrowser();
        var admin = await AdminTokenAsync(client);
        (await SendAsync(client, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web", "openid"))).Dispose();

        using var typeChange = await SendAsync(client, HttpMethod.Put, "/api/v1/clients/web", admin, Worker("web"));
        using var replaced = await SendAsync(client, HttpMethod.Put, "/api/v1/clients/web", admin,
            WebClient("web", "openid", "email") with { DisplayName = "Web", ConsentType = "Implicit" });
        var page = await GetJsonAsync(client, admin, "/api/v1/clients?offset=1&limit=1");
        using var deleted = await SendAsync(client, HttpMethod.Delete, "/api/v1/clients/web", admin);
        using var gone = await SendAsync(client, HttpMethod.Get, "/api/v1/clients/web", admin);
        using var badPage = await SendAsync(client, HttpMethod.Get, "/api/v1/clients?limit=500", admin);

        await AssertProblemAsync(typeChange, HttpStatusCode.BadRequest, "client.type_immutable", "type");
        var body = await ReadJsonAsync(replaced);
        Assert.Equal("Web", body.GetProperty("displayName").GetString());
        Assert.Equal("Implicit", body.GetProperty("consentType").GetString());
        Assert.Equal(["email", "openid"], Strings(body.GetProperty("scopes")));
        Assert.Equal(2, page.GetProperty("total").GetInt32());
        Assert.Equal(1, page.GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        await AssertProblemAsync(badPage, HttpStatusCode.BadRequest, "page.limit_invalid", "limit");
    }

    [Fact]
    public async Task Scopes_list_the_built_in_ones_and_cannot_be_deleted_while_a_client_uses_them()
    {
        await using var factory = await StartAsync(await database.CreateDatabaseAsync());
        using var client = factory.CreateBrowser();
        var admin = await AdminTokenAsync(client);
        await CreateScopeAsync(client, admin, "orders.read", "orders-api");
        await CreateWorkerAsync(client, admin, "worker", "orders.read");

        var list = await GetJsonAsync(client, admin, "/api/v1/scopes");
        using var inUse = await SendAsync(client, HttpMethod.Delete, "/api/v1/scopes/orders.read", admin);
        using var builtIn = await SendAsync(client, HttpMethod.Put, "/api/v1/scopes/openid", admin, new { displayName = "Mine" });
        using var reservedName = await SendAsync(client, HttpMethod.Post, "/api/v1/scopes", admin, new { name = "sharpid.users" });
        using var updated = await SendAsync(client, HttpMethod.Put, "/api/v1/scopes/orders.read", admin, new { displayName = "Read orders", resources = new[] { "orders-api", "billing-api" } });
        (await SendAsync(client, HttpMethod.Delete, "/api/v1/clients/worker", admin)).Dispose();
        using var deleted = await SendAsync(client, HttpMethod.Delete, "/api/v1/scopes/orders.read", admin);

        Assert.Equal(7, list.GetProperty("total").GetInt32());
        Assert.Equal(
            ["openid", "profile", "email", "phone", "offline_access", AdminScope, "orders.read"],
            list.GetProperty("items").EnumerateArray().Select(scope => scope.GetProperty("name").GetString()));
        Assert.Equal(6, list.GetProperty("items").EnumerateArray().Count(scope => scope.GetProperty("builtIn").GetBoolean()));
        await AssertProblemAsync(inUse, HttpStatusCode.Conflict, "scope.in_use", field: null);
        Assert.Contains("worker", (await ReadJsonAsync(inUse)).GetProperty("detail").GetString(), StringComparison.Ordinal);
        await AssertProblemAsync(builtIn, HttpStatusCode.BadRequest, "scope.reserved", "name");
        await AssertProblemAsync(reservedName, HttpStatusCode.BadRequest, "scope.reserved", "name");
        Assert.Equal(["billing-api", "orders-api"], Strings((await ReadJsonAsync(updated)).GetProperty("resources")));
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task Replicas_starting_together_with_a_new_admin_secret_all_start_and_the_new_secret_works()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await (await StartAsync(connectionString)).DisposeAsync();
        var factories = Enumerable.Range(0, 3).Select(_ => CreateFactory(connectionString, OtherAdminSecret)).ToList();

        try
        {
            await Task.WhenAll(factories.Select(factory => Task.Run(() => factory.CreateClient().Dispose(), Cancellation)));

            using var client = factories[0].CreateBrowser();
            await factories[0].Services.GetRequiredService<ServerKeyRing>().WhenLoaded.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
            Assert.NotEmpty(await AdminTokenAsync(client, OtherAdminSecret));
        }
        finally
        {
            foreach (var factory in factories)
            {
                await factory.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task Admin_writes_are_logged_with_the_calling_client_the_operation_and_the_target()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = await StartAsync(connectionString, settings: [("Logging:Database:Enabled", "true")]);
        using var client = factory.CreateBrowser();
        var admin = await AdminTokenAsync(client);

        await CreateWorkerAsync(client, admin, "logged-worker");

        Assert.True(await WaitForLogAsync(
            connectionString,
            $"{database.Quote("Message")} LIKE '%sharpid-admin%Clients.Create%logged-worker%'"));
    }

    [Fact]
    public async Task A_write_that_loses_a_race_answers_409_with_problem_details()
    {
        await using var factory = await StartAsync(await database.CreateDatabaseAsync(), configureServices: services =>
        {
            var registry = services.Last(descriptor => descriptor.ServiceType == typeof(IClientRegistry));
            services.Add(new ServiceDescriptor(registry.ImplementationType!, registry.ImplementationType!, registry.Lifetime));
            services.AddScoped<IClientRegistry>(provider =>
                new ConflictingUpdates((IClientRegistry)provider.GetRequiredService(registry.ImplementationType!)));
        });
        using var client = factory.CreateBrowser();
        var admin = await AdminTokenAsync(client);
        (await SendAsync(client, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web", "openid"))).Dispose();

        using var response = await SendAsync(client, HttpMethod.Put, "/api/v1/clients/web", admin, WebClient("web", "openid"));

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "request.conflict", field: null);
    }

    [Fact]
    public async Task Deleting_a_client_deletes_its_consents_and_tokens()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = await StartAsync(connectionString);
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        (await SendAsync(browser, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web", "openid", "offline_access"))).Dispose();
        (await RegisterAsync(browser, Email)).Dispose();
        await SignInAsync(browser, "web", "openid offline_access");
        var webTokens = await CountForWebAsync(connectionString, "OpenIddictTokens");
        var tokensBefore = await CountAsync(connectionString, "OpenIddictTokens");
        Assert.True(webTokens > 0);
        Assert.True(await CountForWebAsync(connectionString, "OpenIddictAuthorizations") > 0);

        using var deleted = await SendAsync(browser, HttpMethod.Delete, "/api/v1/clients/web", admin);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(tokensBefore - webTokens, await CountAsync(connectionString, "OpenIddictTokens"));
        Assert.Equal(0, await CountAsync(connectionString, "OpenIddictAuthorizations"));
    }

    [Fact]
    public async Task Api_docs_list_the_admin_api_only_when_enabled()
    {
        await using var enabled = await StartAsync(await database.CreateDatabaseAsync(), AdminSecret, [("ApiDocs:Enabled", "true")]);
        await using var disabled = await StartAsync(await database.CreateDatabaseAsync());
        using var client = enabled.CreateBrowser();
        using var other = disabled.CreateBrowser();

        var document = await client.GetStringAsync("/openapi/v1.json", Cancellation);
        using var scalar = await client.GetAsync("/scalar/", Cancellation);
        using var hiddenDocument = await other.GetAsync("/openapi/v1.json", Cancellation);
        using var hiddenScalar = await other.GetAsync("/scalar", Cancellation);

        Assert.Contains("/api/v1/clients/{id}", document, StringComparison.Ordinal);
        Assert.Contains("/api/v1/scopes", document, StringComparison.Ordinal);
        Assert.DoesNotContain("/account", document, StringComparison.Ordinal);
        Assert.DoesNotContain("/connect", document, StringComparison.Ordinal);
        Assert.Contains("bearer", document, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, scalar.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hiddenDocument.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hiddenScalar.StatusCode);
    }

    private static ClientBody WebClient(string clientId, params string[] scopes) => new()
    {
        ClientId = clientId,
        Type = "Public",
        GrantTypes = ["authorization_code", "refresh_token"],
        Scopes = scopes,
        RedirectUris = [RedirectUri],
        PostLogoutRedirectUris = [PostLogoutRedirectUri],
    };

    private static ClientBody Worker(string clientId, params string[] scopes) => new()
    {
        ClientId = clientId,
        Type = "Confidential",
        GrantTypes = ["client_credentials"],
        Scopes = scopes,
    };

    private static async Task<string> AdminTokenAsync(HttpClient client, string secret = AdminSecret) =>
        await TokenAsync(client, AdminClientId, secret, AdminScope);

    private static async Task<string> TokenAsync(HttpClient client, string clientId, string secret, string scope)
    {
        using var response = await PostTokenAsync(client, clientId, secret, ("grant_type", "client_credentials"), ("scope", scope));
        var body = await ReadJsonAsync(response);

        Assert.True(response.IsSuccessStatusCode, body.ToString());

        return body.GetProperty("access_token").GetString()!;
    }

    private static async Task CreateScopeAsync(HttpClient client, string admin, string name, params string[] resources)
    {
        using var response = await SendAsync(client, HttpMethod.Post, "/api/v1/scopes", admin, new { name, resources });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    /// <summary>Creates a confidential worker through the API and returns its generated secret.</summary>
    private static async Task<string> CreateWorkerAsync(HttpClient client, string admin, string clientId, params string[] scopes)
    {
        using var response = await SendAsync(client, HttpMethod.Post, "/api/v1/clients", admin, Worker(clientId, scopes));
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return body.GetProperty("clientSecret").GetString()!;
    }

    /// <summary>A scope for the admin resource that the API refuses to create, standing in for a misconfigured database.</summary>
    private static async Task CreateScopeWithAdminResourceAsync(SharpIdFactory factory, string name)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IOpenIddictScopeManager>()
            .CreateAsync(new OpenIddictScopeDescriptor { Name = name, Resources = { "sharpid" } }, Cancellation);
    }

    private static async Task GrantScopeAsync(SharpIdFactory factory, string clientId, string scopeName)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var application = await applications.FindByClientIdAsync(clientId, Cancellation);
        var descriptor = new OpenIddictApplicationDescriptor();
        await applications.PopulateAsync(descriptor, application!, Cancellation);
        descriptor.Permissions.Add(OpenIddictConstants.Permissions.Prefixes.Scope + scopeName);
        await applications.UpdateAsync(application!, descriptor, Cancellation);
    }

    private static async Task<string> SignInAsync(HttpClient browser, string clientId, string scope)
    {
        var pkce = NewPkce();
        using var authorize = await browser.GetAsync(AuthorizePath(clientId, scope, pkce), Cancellation);
        var response = authorize;

        if (authorize.StatusCode == HttpStatusCode.OK)
        {
            response = await SubmitAsync(browser, await authorize.Content.ReadAsStringAsync(Cancellation), "/connect/authorize", "submit.accept");
        }

        using var _ = response;
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var code = QueryValue(response.Headers.Location, "code") ?? throw new InvalidOperationException(response.Headers.Location?.ToString());

        return (await RedeemAsync(browser, clientId, code, pkce.Verifier)).GetProperty("access_token").GetString()!;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, string token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: JsonSerializerOptions.Web);
        }

        return await client.SendAsync(request, Cancellation);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string token, string path)
    {
        using var response = await SendAsync(client, HttpMethod.Get, path, token);
        var body = await ReadJsonAsync(response);

        Assert.True(response.IsSuccessStatusCode, body.ToString());

        return body;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code, string? field)
    {
        var body = await ReadJsonAsync(response);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(
            body.GetProperty("errors").EnumerateArray(),
            error => error.GetProperty("code").GetString() == code
                && (field is null || error.GetProperty("field").GetString() == field));
    }

    private static List<string?> Strings(JsonElement array) => [.. array.EnumerateArray().Select(item => item.GetString())];

    private async Task<SharpIdFactory> StartAsync(
        string connectionString,
        string? adminSecret = AdminSecret,
        (string Key, string Value)[]? settings = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var factory = CreateFactory(connectionString, adminSecret, configureServices, settings ?? []);
        factory.CreateClient().Dispose();
        await factory.Services.GetRequiredService<ServerKeyRing>().WhenLoaded.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

        return factory;
    }

    private SharpIdFactory CreateFactory(string connectionString, string? adminSecret, params (string Key, string Value)[] settings) =>
        CreateFactory(connectionString, adminSecret, configureServices: null, settings);

    private SharpIdFactory CreateFactory(
        string connectionString,
        string? adminSecret,
        Action<IServiceCollection>? configureServices,
        params (string Key, string Value)[] settings)
    {
        var values = new Dictionary<string, string?>
        {
            ["Database:Provider"] = database.Provider.ToString(),
            ["Database:ConnectionString"] = connectionString,
            ["Logging:Database:Enabled"] = "false",
            ["Bootstrap:AdminClientSecret"] = adminSecret,
        };

        foreach (var (key, value) in settings)
        {
            values[key] = value;
        }

        return new SharpIdFactory(values, configureServices);
    }

    private Task<int> CountAsync(string connectionString, string table) =>
        database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote(table)}");

    private Task<int> CountForWebAsync(string connectionString, string table) =>
        database.ScalarAsync<int>(
            connectionString,
            $"SELECT COUNT(*) FROM {database.Quote(table)} WHERE {database.Quote("ApplicationId")} IN "
            + $"(SELECT {database.Quote("Id")} FROM {database.Quote("OpenIddictApplications")} WHERE {database.Quote("ClientId")} = 'web')");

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

    /// <summary>Reports every client update as lost to a concurrent write.</summary>
    private sealed class ConflictingUpdates(IClientRegistry inner) : IClientRegistry
    {
        public Task<ClientDto?> FindAsync(string clientId, CancellationToken cancellationToken = default) => inner.FindAsync(clientId, cancellationToken);

        public Task<Page<ClientDto>> ListAsync(PageRequest page, CancellationToken cancellationToken = default) => inner.ListAsync(page, cancellationToken);

        public Task<bool> TryCreateAsync(ClientDto client, string? secret, CancellationToken cancellationToken = default) =>
            inner.TryCreateAsync(client, secret, cancellationToken);

        public Task<bool> UpdateAsync(ClientDto client, CancellationToken cancellationToken = default) =>
            throw new ConcurrencyConflictException("Another write saved first.");

        public Task<bool> HasSecretAsync(string clientId, string secret, CancellationToken cancellationToken = default) =>
            inner.HasSecretAsync(clientId, secret, cancellationToken);

        public Task<bool> SetSecretAsync(string clientId, string secret, CancellationToken cancellationToken = default) =>
            inner.SetSecretAsync(clientId, secret, cancellationToken);

        public Task<bool> DeleteAsync(string clientId, CancellationToken cancellationToken = default) => inner.DeleteAsync(clientId, cancellationToken);

        public Task<IReadOnlyList<string>> ListUsingScopeAsync(string scope, CancellationToken cancellationToken = default) =>
            inner.ListUsingScopeAsync(scope, cancellationToken);
    }

    private sealed record ClientBody
    {
        public string? ClientId { get; init; }

        public string? DisplayName { get; init; }

        public string? Type { get; init; }

        public string? ConsentType { get; init; }

        public string[] GrantTypes { get; init; } = [];

        public string[] Scopes { get; init; } = [];

        public string[] RedirectUris { get; init; } = [];

        public string[] PostLogoutRedirectUris { get; init; } = [];
    }
}

public sealed class PostgreSqlAdminApiTests(PostgreSqlFixture database)
    : AdminApiTests(database), IClassFixture<PostgreSqlFixture>;

public sealed class SqlServerAdminApiTests(SqlServerFixture database)
    : AdminApiTests(database), IClassFixture<SqlServerFixture>;
