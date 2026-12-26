using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>Plays the client and the browser of an Authorization Code Flow against an in-memory SharpId.</summary>
internal static partial class OidcTestClient
{
    public const string Issuer = "https://auth.example.com/";
    public const string RedirectUri = "https://app.example.com/callback";
    public const string PostLogoutRedirectUri = "https://app.example.com/signed-out";
    public const string Password = "Sharp-Id-2026";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static async Task CreateClientAsync(
        IServiceProvider services, string clientId, string consentType = ConsentTypes.Explicit, string? secret = null,
        params string[] extraPermissions)
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = clientId,
            ClientSecret = secret,
            ClientType = secret is null ? ClientTypes.Public : ClientTypes.Confidential,
            ConsentType = consentType,
            DisplayName = "Test App",
            RedirectUris = { new Uri(RedirectUri) },
            PostLogoutRedirectUris = { new Uri(PostLogoutRedirectUri) },
            Permissions =
            {
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.Token,
                Permissions.Endpoints.EndSession,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.ResponseTypes.Code,
                Permissions.Scopes.Email,
                Permissions.Scopes.Profile,
                Permissions.Scopes.Phone,
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange },
        };
        descriptor.Permissions.UnionWith(extraPermissions);

        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>().CreateAsync(descriptor, Cancellation);
    }

    public static Pkce NewPkce()
    {
        var verifier = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

        return new Pkce(verifier, Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }

    public static string AuthorizePath(string clientId, string scope, Pkce? pkce, params (string Name, string Value)[] extra)
    {
        var parameters = new Dictionary<string, string?>
        {
            ["client_id"] = clientId,
            ["redirect_uri"] = RedirectUri,
            ["response_type"] = "code",
            ["scope"] = scope,
            ["state"] = "state-123",
        };

        if (pkce is not null)
        {
            parameters["code_challenge"] = pkce.Challenge;
            parameters["code_challenge_method"] = "S256";
        }

        foreach (var (name, value) in extra)
        {
            parameters[name] = value;
        }

        return QueryHelpers.AddQueryString("/connect/authorize", parameters);
    }

    /// <summary>Registers a user in the browser, which leaves it signed in.</summary>
    public static async Task<HttpResponseMessage> RegisterAsync(HttpClient browser, string email)
    {
        var token = Token(await browser.GetStringAsync("/account/register", Cancellation));

        return await PostFormAsync(
            browser, "/account/register", [("Email", email), ("Password", Password), ("ConfirmPassword", Password), (AntiforgeryName, token)]);
    }

    /// <summary>Opens a page and posts the fields with its antiforgery token, as a browser submitting its form would.</summary>
    public static async Task<HttpResponseMessage> PostFromPageAsync(
        HttpClient browser, string page, string action, params (string Name, string Value)[] fields)
    {
        var token = Token(await browser.GetStringAsync(page, Cancellation));

        return await PostFormAsync(browser, action, [.. fields, (AntiforgeryName, token)]);
    }

    /// <summary>Posts the fields with the antiforgery token of a page already read.</summary>
    public static Task<HttpResponseMessage> PostWithTokenOfAsync(
        HttpClient browser, string html, string action, params (string Name, string Value)[] fields) =>
        PostFormAsync(browser, action, [.. fields, (AntiforgeryName, Token(html))]);

    /// <summary>The value of a hidden input the tag helpers rendered.</summary>
    public static string HiddenValue(string html, string name) =>
        Regex.Match(html, $"name=\"{Regex.Escape(name)}\" value=\"([^\"]*)\"") is { Success: true } match
            ? WebUtility.HtmlDecode(match.Groups[1].Value)
            : throw new InvalidOperationException($"The page has no hidden {name}.");

    public static async Task<HttpResponseMessage> LoginWithAsync(HttpClient browser, string email, string password)
    {
        var token = Token(await browser.GetStringAsync("/account/login", Cancellation));

        return await PostFormAsync(browser, "/account/login", [("Email", email), ("Password", password), ("ReturnUrl", string.Empty), (AntiforgeryName, token)]);
    }

    public static bool SetsSession(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies)
        && cookies.Any(value => value.StartsWith("__Host-sharpid=", StringComparison.Ordinal) && !value.StartsWith("__Host-sharpid=;", StringComparison.Ordinal));

    public static async Task<HttpResponseMessage> LoginAsync(HttpClient browser, string email, string? returnUrl)
    {
        var token = Token(await browser.GetStringAsync("/account/login", Cancellation));

        return await PostFormAsync(
            browser, "/account/login", [("Email", email), ("Password", Password), ("ReturnUrl", returnUrl ?? string.Empty), (AntiforgeryName, token)]);
    }

    /// <summary>Presses a button of a page's form, posting its hidden fields and antiforgery token.</summary>
    public static async Task<HttpResponseMessage> SubmitAsync(HttpClient browser, string page, string action, string button)
    {
        var fields = HiddenField().Matches(page)
            .Select(match => (WebUtility.HtmlDecode(match.Groups[1].Value), WebUtility.HtmlDecode(match.Groups[2].Value)))
            .Append((AntiforgeryName, Token(page)))
            .Append((button, "yes"));

        return await PostFormAsync(browser, action, [.. fields]);
    }

    public static string? QueryValue(Uri? location, string name) =>
        location is null ? null : QueryHelpers.ParseQuery(location.Query).TryGetValue(name, out var value) ? value.ToString() : null;

    public static async Task<JsonElement> RedeemAsync(
        HttpClient client, string clientId, string code, string verifier, ClientSecret? secret = null)
    {
        using var response = await PostTokenRequestAsync(client, clientId, code, verifier, secret);
        var body = await response.Content.ReadAsStringAsync(Cancellation);

        Assert.True(response.IsSuccessStatusCode, body);

        return JsonDocument.Parse(body).RootElement.Clone();
    }

    public static async Task<HttpResponseMessage> PostTokenRequestAsync(
        HttpClient client, string clientId, string code, string verifier, ClientSecret? secret = null)
    {
        (string Name, string Value)[] fields =
            [("grant_type", "authorization_code"), ("code", code), ("redirect_uri", RedirectUri), ("code_verifier", verifier)];
        using var request = new HttpRequestMessage(HttpMethod.Post, "/connect/token");

        if (secret is { InHeader: true })
        {
            request.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{secret.Value}")));
        }
        else
        {
            fields = [.. fields, ("client_id", clientId)];

            if (secret is not null)
            {
                fields = [.. fields, ("client_secret", secret.Value)];
            }
        }

        request.Content = new FormUrlEncodedContent(fields.Select(field => KeyValuePair.Create(field.Name, field.Value)));

        return await client.SendAsync(request, Cancellation);
    }

    /// <summary>Posts a token request with the given fields, authenticating a confidential client with client_secret_basic.</summary>
    public static async Task<HttpResponseMessage> PostTokenAsync(
        HttpClient client, string clientId, string? secret, params (string Name, string Value)[] fields)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/connect/token");

        if (secret is null)
        {
            fields = [.. fields, ("client_id", clientId)];
        }
        else
        {
            request.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{secret}")));
        }

        request.Content = new FormUrlEncodedContent(fields.Select(field => KeyValuePair.Create(field.Name, field.Value)));

        return await client.SendAsync(request, Cancellation);
    }

    public static Task<HttpResponseMessage> PostRefreshAsync(HttpClient client, string clientId, string refreshToken) =>
        PostTokenAsync(client, clientId, secret: null, ("grant_type", "refresh_token"), ("refresh_token", refreshToken));

    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation)).RootElement.Clone();

    /// <summary>Checks that the browser stays on SharpId with a page that names the error, and returns the page.</summary>
    public static async Task<string> AssertErrorPageAsync(HttpResponseMessage response, string error, HttpStatusCode status = HttpStatusCode.BadRequest)
    {
        var page = await response.Content.ReadAsStringAsync(Cancellation);

        Assert.Equal(status, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains($"<p class=\"hint\">{error}: ", page, StringComparison.Ordinal);

        return page;
    }

    public static async Task<string> JwksAsync(HttpClient client) => await client.GetStringAsync("/.well-known/jwks", Cancellation);

    public static async Task<JsonWebToken> ValidateAsync(string token, string jwks, string? audience)
    {
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = Issuer,
            ValidAudience = audience,
            ValidateAudience = audience is not null,
            IssuerSigningKeys = new JsonWebKeySet(jwks).GetSigningKeys(),
        });

        Assert.True(result.IsValid, result.Exception?.Message);

        return (JsonWebToken)result.SecurityToken;
    }

    public static string SessionCookie(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith("__Host-sharpid=", StringComparison.Ordinal)).Split(';')[0];

    public static bool ClearsSession(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies)
        && cookies.Any(value => value.StartsWith("__Host-sharpid=;", StringComparison.Ordinal)
            && value.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));

    private const string AntiforgeryName = "__RequestVerificationToken";

    private static Task<HttpResponseMessage> PostFormAsync(HttpClient client, string path, (string Name, string Value)[] fields) =>
        client.PostAsync(path, new FormUrlEncodedContent(fields.Select(field => KeyValuePair.Create(field.Name, field.Value))), Cancellation);

    private static string Token(string html) => AntiforgeryField().Match(html) is { Success: true } match
        ? WebUtility.HtmlDecode(match.Groups[1].Value)
        : throw new InvalidOperationException("The page has no antiforgery token.");

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryField();

    [GeneratedRegex("<input type=\"hidden\" name=\"([^\"]+)\" value=\"([^\"]*)\" />")]
    private static partial Regex HiddenField();
}

internal sealed record Pkce(string Verifier, string Challenge);

/// <summary>A confidential client's secret, sent with client_secret_basic when <see cref="InHeader"/> is true and client_secret_post otherwise.</summary>
internal sealed record ClientSecret(string Value, bool InHeader);
