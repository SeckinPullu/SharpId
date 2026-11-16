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
    public async Task Reserved_and_malformed_resources_are_rejected(string resource) =>
        Assert.Contains("Resources[0]", await ErrorsAsync(new ScopeRequest { Name = "orders", Resources = [resource] }));

    [Fact]
    public async Task A_description_is_at_most_1000_characters() =>
        Assert.Contains(
            nameof(ScopeRequest.Description),
            await ErrorsAsync(new ScopeRequest { Name = "orders", Description = new string('d', 1001) }));

    private static async Task<List<string>> ErrorsAsync(ScopeRequest request) =>
        [.. (await new ScopeRequestValidator().ValidateAsync(request, Cancellation)).Errors.Select(error => error.PropertyName)];
}
