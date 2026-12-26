using SharpId.Application.Options;
using SharpId.Application.Scopes;

namespace SharpId.Application.UnitTests;

public sealed class ScopeRequestValidatorTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_api_scope_with_resources_is_valid() =>
        Assert.Empty(await ErrorsAsync(new ScopeRequest { Name = "orders:read", Resources = ["orders-api"] }));

    [Theory]
    [InlineData("")]
    [InlineData("Orders")]
    [InlineData("orders read")]
    [InlineData(".orders")]
    public async Task A_name_must_be_lowercase_letters_digits_and_separators(string name) =>
        Assert.Contains(nameof(ScopeRequest.Name), await ErrorsAsync(new ScopeRequest { Name = name }));

    [Theory]
    [InlineData("openid")]
    [InlineData("offline_access")]
    [InlineData("sharpid.admin")]
    [InlineData("sharpid.other")]
    public async Task Built_in_names_and_the_sharpid_prefix_are_reserved(string name) =>
        Assert.Contains(nameof(ScopeRequest.Name), await ErrorsAsync(new ScopeRequest { Name = name }));

    [Theory]
    [InlineData("sharpid")]
    [InlineData("Orders")]
    [InlineData("")]
    [InlineData("/mcp")]
    [InlineData("https://mcp.example.com/mcp#")]
    [InlineData("https://mcp.example.com/mcp#tools")]
    [InlineData(" https://mcp.example.com/mcp")]
    [InlineData("https://mcp.example.com/mcp\n")]
    [InlineData("https://mcp.example.com/my mcp")]
    [InlineData("http://mcp.example.com/mcp")]
    [InlineData("http://localhost:8000/mcp")]
    [InlineData("ftp://mcp.example.com/mcp")]
    [InlineData("com.example.app:/mcp")]
    public async Task Reserved_and_malformed_resources_are_rejected(string resource) =>
        Assert.Contains("Resources[0]", await ErrorsAsync(new ScopeRequest { Name = "orders", Resources = [resource] }));

    [Theory]
    [InlineData("https://mcp.example.com")]
    [InlineData("https://mcp.example.com/mcp")]
    [InlineData("https://mcp.example.com/mcp/")]
    [InlineData("https://MCP.example.com:8443/Mcp?tenant=1")]
    public async Task A_resource_can_be_an_https_url(string resource) =>
        Assert.Empty(await ErrorsAsync(new ScopeRequest { Name = "meetings.read", Resources = [resource] }));

    [Theory]
    [InlineData("http://localhost:8000/mcp", true)]
    [InlineData("http://127.0.0.1:8000/mcp", true)]
    [InlineData("http://[::1]:8000/mcp", true)]
    [InlineData("http://mcp.example.com/mcp", false)]
    public async Task Without_required_https_an_http_resource_must_be_on_a_loopback_host(string resource, bool allowed) =>
        Assert.Equal(allowed, (await ErrorsAsync(new ScopeRequest { Name = "meetings.read", Resources = [resource] }, requireHttps: false)).Count == 0);

    [Theory]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public async Task A_resource_url_is_at_most_500_characters(int length, bool allowed) =>
        Assert.Equal(allowed, (await ErrorsAsync(
            new ScopeRequest { Name = "meetings.read", Resources = ["https://mcp.example.com/".PadRight(length, 'a')] })).Count == 0);

    [Fact]
    public async Task A_description_is_at_most_1000_characters() =>
        Assert.Contains(
            nameof(ScopeRequest.Description),
            await ErrorsAsync(new ScopeRequest { Name = "orders", Description = new string('d', 1001) }));

    private static async Task<List<string>> ErrorsAsync(ScopeRequest request, bool requireHttps = true) =>
        [.. (await new ScopeRequestValidator(new ServerOptions { RequireHttps = requireHttps }).ValidateAsync(request, Cancellation)).Errors.Select(error => error.PropertyName)];
}
