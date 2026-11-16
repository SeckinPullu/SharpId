using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Clients;
using SharpId.Application.Options;

namespace SharpId.Application.UnitTests;

public sealed class ClientRequestValidatorTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    internal static ClientRequest WebClient => new()
    {
        ClientId = "web",
        Type = ClientType.Public,
        GrantTypes = [GrantTypes.AuthorizationCode, GrantTypes.RefreshToken],
        Scopes = ["openid", "email", "offline_access"],
        RedirectUris = ["https://app.example.com/callback"],
        PostLogoutRedirectUris = ["https://app.example.com/signed-out"],
    };

    internal static ClientRequest Worker => new()
    {
        ClientId = "worker",
        Type = ClientType.Confidential,
        GrantTypes = [GrantTypes.ClientCredentials],
        Scopes = ["orders.read"],
    };

    [Fact]
    public async Task A_web_client_and_a_worker_are_valid()
    {
        Assert.Empty(await ErrorsAsync(WebClient));
        Assert.Empty(await ErrorsAsync(Worker));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Web")]
    [InlineData("-web")]
    [InlineData("web app")]
    [InlineData("web\n")]
    public async Task A_client_id_must_be_lowercase_letters_digits_and_separators(string clientId) =>
        Assert.Contains(nameof(ClientRequest.ClientId), await ErrorsAsync(WebClient with { ClientId = clientId }));

    [Fact]
    public async Task A_client_id_is_at_most_100_characters() =>
        Assert.Contains(nameof(ClientRequest.ClientId), await ErrorsAsync(WebClient with { ClientId = new string('a', 101) }));

    [Fact]
    public async Task The_admin_client_id_is_reserved() =>
        Assert.Contains(nameof(ClientRequest.ClientId), await ErrorsAsync(WebClient with { ClientId = "sharpid-admin" }));

    [Fact]
    public async Task A_type_is_required() =>
        Assert.Contains(nameof(ClientRequest.Type), await ErrorsAsync(WebClient with { Type = null }));

    [Fact]
    public async Task At_least_one_grant_type_is_required() =>
        Assert.Contains(nameof(ClientRequest.GrantTypes), await ErrorsAsync(WebClient with { GrantTypes = [] }));

    [Fact]
    public async Task An_unknown_grant_type_is_rejected() =>
        Assert.Contains("GrantTypes[0]", await ErrorsAsync(Worker with { GrantTypes = ["password"] }));

    [Fact]
    public async Task Client_credentials_need_a_confidential_client() =>
        Assert.Contains(nameof(ClientRequest.GrantTypes), await ErrorsAsync(Worker with { Type = ClientType.Public }));

    [Fact]
    public async Task The_authorization_code_grant_needs_a_redirect_uri() =>
        Assert.Contains(nameof(ClientRequest.RedirectUris), await ErrorsAsync(WebClient with { RedirectUris = [] }));

    [Fact]
    public async Task The_refresh_token_grant_needs_the_authorization_code_grant() =>
        Assert.Contains(
            nameof(ClientRequest.GrantTypes),
            await ErrorsAsync(Worker with { GrantTypes = [GrantTypes.ClientCredentials, GrantTypes.RefreshToken] }));

    [Theory]
    [InlineData("openid")]
    [InlineData("email")]
    [InlineData("profile")]
    [InlineData("phone")]
    [InlineData("offline_access")]
    public async Task A_client_acting_for_itself_cannot_have_user_scopes(string scope) =>
        Assert.Contains(nameof(ClientRequest.Scopes), await ErrorsAsync(Worker with { Scopes = [scope] }));

    [Fact]
    public async Task No_client_can_have_the_admin_scope() =>
        Assert.Contains("Scopes[0]", await ErrorsAsync(Worker with { Scopes = ["sharpid.admin"] }));

    [Theory]
    [InlineData("https://app.example.com/callback")]
    [InlineData("http://localhost:5555/callback")]
    [InlineData("http://127.0.0.1/callback")]
    [InlineData("http://[::1]:8080/callback")]
    [InlineData("com.example.app:/callback")]
    public async Task Https_loopback_http_and_private_use_schemes_are_allowed(string uri) =>
        Assert.Empty(await ErrorsAsync(WebClient with { RedirectUris = [uri], PostLogoutRedirectUris = [uri] }));

    [Theory]
    [InlineData("http://app.example.com/callback")]
    [InlineData("https://app.example.com/callback#fragment")]
    [InlineData("/callback")]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    public async Task Other_redirect_uris_are_rejected(string uri)
    {
        var errors = await ErrorsAsync(WebClient with { RedirectUris = [uri], PostLogoutRedirectUris = [uri] });

        Assert.Contains("RedirectUris[0]", errors);
        Assert.Contains("PostLogoutRedirectUris[0]", errors);
    }

    [Fact]
    public async Task Plain_http_is_allowed_once_https_is_not_required() =>
        Assert.Empty(await ErrorsAsync(WebClient with { RedirectUris = ["http://app.example.com/callback"] }, requireHttps: false));

    private static async Task<List<string>> ErrorsAsync(ClientRequest request, bool requireHttps = true)
    {
        var validator = new ClientRequestValidator(new ServerOptions { RequireHttps = requireHttps });

        return [.. (await validator.ValidateAsync(request, Cancellation)).Errors.Select(error => error.PropertyName)];
    }
}
