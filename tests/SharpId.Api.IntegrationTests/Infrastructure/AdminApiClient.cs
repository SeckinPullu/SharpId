using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SharpId.Infrastructure.OpenIdConnect;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>Starts SharpId with the Admin API on and calls it as the admin client.</summary>
internal static class AdminApiClient
{
    public const string AdminClientId = "sharpid-admin";
    public const string AdminScope = "sharpid.admin";
    public const string AdminSecret = "admin-secret-for-tests-0123456789abcdef";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>Starts a host on the database and waits until it answers, keys loaded.</summary>
    public static async Task<SharpIdFactory> StartAdminAsync(
        DatabaseFixture database,
        string connectionString,
        string? adminSecret = AdminSecret,
        (string Key, string Value)[]? settings = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var factory = CreateAdminFactory(database, connectionString, adminSecret, configureServices, settings ?? []);
        factory.CreateClient().Dispose();
        await factory.Services.GetRequiredService<ServerKeyRing>().WhenLoaded.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

        return factory;
    }

    public static SharpIdFactory CreateAdminFactory(
        DatabaseFixture database,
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

    public static ClientBody WebClient(string clientId, params string[] scopes) => new()
    {
        ClientId = clientId,
        Type = "Public",
        GrantTypes = ["authorization_code", "refresh_token"],
        Scopes = scopes,
        RedirectUris = [RedirectUri],
        PostLogoutRedirectUris = [PostLogoutRedirectUri],
    };

    public static ClientBody Worker(string clientId, params string[] scopes) => new()
    {
        ClientId = clientId,
        Type = "Confidential",
        GrantTypes = ["client_credentials"],
        Scopes = scopes,
    };

    public static Task<string> AdminTokenAsync(HttpClient client, string secret = AdminSecret) =>
        TokenAsync(client, AdminClientId, secret, AdminScope);

    public static async Task<string> TokenAsync(HttpClient client, string clientId, string secret, string scope)
    {
        using var response = await PostTokenAsync(client, clientId, secret, ("grant_type", "client_credentials"), ("scope", scope));
        var body = await ReadJsonAsync(response);

        Assert.True(response.IsSuccessStatusCode, body.ToString());

        return body.GetProperty("access_token").GetString()!;
    }

    /// <summary>Runs the Authorization Code Flow in a signed-in browser, approving consent when asked, and returns the token response.</summary>
    public static async Task<JsonElement> SignInForTokensAsync(HttpClient browser, string clientId, string scope)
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

        return await RedeemAsync(browser, clientId, code, pkce.Verifier);
    }

    public static async Task<string> SignInAsync(HttpClient browser, string clientId, string scope) =>
        (await SignInForTokensAsync(browser, clientId, scope)).GetProperty("access_token").GetString()!;

    public static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, string token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: JsonSerializerOptions.Web);
        }

        return await client.SendAsync(request, Cancellation);
    }

    public static async Task<JsonElement> GetJsonAsync(HttpClient client, string token, string path)
    {
        using var response = await SendAsync(client, HttpMethod.Get, path, token);
        var body = await ReadJsonAsync(response);

        Assert.True(response.IsSuccessStatusCode, body.ToString());

        return body;
    }

    /// <summary>Sends a write and checks it succeeded, returning its body or an empty element for 204.</summary>
    public static async Task<JsonElement> WriteAsync(HttpClient client, HttpMethod method, string path, string token, object? body = null)
    {
        using var response = await SendAsync(client, method, path, token, body);
        var text = await response.Content.ReadAsStringAsync(Cancellation);

        Assert.True(response.IsSuccessStatusCode, text);

        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    public static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code, string? field)
    {
        var body = await ReadJsonAsync(response);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(
            body.GetProperty("errors").EnumerateArray(),
            error => error.GetProperty("code").GetString() == code
                && (field is null || error.GetProperty("field").GetString() == field));
    }

    public static List<string?> Strings(JsonElement array) => [.. array.EnumerateArray().Select(item => item.GetString())];

    internal sealed record ClientBody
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
