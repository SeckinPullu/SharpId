using NSubstitute;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Authorization;
using SharpId.Application.Common;
using SharpId.Application.Scopes;

namespace SharpId.Application.UnitTests;

public sealed class ResourceServiceTests
{
    private const string ClientId = "web";
    private const string Mcp = "https://mcp.example.com/mcp";
    private const string Orders = "https://orders.example.com";

    private static readonly ScopeDto[] Stored =
    [
        new() { Name = "meetings.read", Resources = [Mcp] },
        new() { Name = "meetings.write", Resources = [Mcp, Orders] },
        new() { Name = "orders.read", Resources = [Orders] },
        new() { Name = "plain" },
    ];

    private readonly IScopeRegistry _scopes = Substitute.For<IScopeRegistry>();
    private readonly TestLogger<ResourceService> _logger = new();

    public ResourceServiceTests()
    {
        _scopes.FindManyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => [.. Stored.Where(scope => call.Arg<IReadOnlyCollection<string>>().Contains(scope.Name))]);
        _scopes.HasResourceAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Stored.Any(scope => scope.Resources.Contains(call.Arg<string>())));
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("meetings.read")]
    [InlineData("openid offline_access meetings.read meetings.write")]
    public async Task A_resource_every_stored_scope_lists_is_accepted(string scopes) =>
        Assert.True((await AuthorizeAsync(scopes, Mcp)).IsSuccess);

    [Fact]
    public async Task A_request_without_a_resource_reads_no_scopes()
    {
        Assert.True((await AuthorizeAsync("orders.read plain")).IsSuccess);
        Assert.True((await ExchangeAsync(bound: null, "orders.read plain")).IsSuccess);

        await _scopes.DidNotReceive().FindManyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("https://unknown.example.com")]
    [InlineData("https://mcp.example.com/mcp/")]
    [InlineData("https://MCP.example.com/mcp")]
    public async Task A_resource_no_scope_lists_exactly_is_an_invalid_target(string resource) =>
        AssertRefused(TokenErrors.InvalidTarget, await AuthorizeAsync("meetings.read", resource));

    [Theory]
    [InlineData(Mcp, Orders)]
    [InlineData(Mcp, Mcp)]
    public async Task More_than_one_resource_is_an_invalid_target(string first, string second)
    {
        AssertRefused(TokenErrors.InvalidTarget, await AuthorizeAsync("meetings.write", first, second));
        AssertRefused(TokenErrors.InvalidTarget, await ExchangeAsync(Mcp, "meetings.write", first, second));
    }

    [Theory]
    [InlineData("meetings.read orders.read", "orders.read")]
    [InlineData("openid plain", "plain")]
    public async Task A_stored_scope_without_the_resource_is_an_invalid_scope(string scopes, string named)
    {
        var result = await AuthorizeAsync(scopes, Mcp);

        AssertRefused(TokenErrors.InvalidScope, result);
        Assert.EndsWith($": {named}.", result.Errors[0].Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("openid email")]
    [InlineData("")]
    public async Task A_resource_none_of_the_scopes_belongs_to_is_an_invalid_target(string scopes) =>
        AssertRefused(TokenErrors.InvalidTarget, await AuthorizeAsync(scopes, Mcp));

    [Fact]
    public async Task Only_the_log_tells_an_unknown_resource_from_one_no_requested_scope_belongs_to()
    {
        var unknown = await AuthorizeAsync("meetings.read", "https://unknown.example.com");
        var unknownWithoutStoredScopes = await AuthorizeAsync("openid", "https://unknown.example.com");
        var known = await AuthorizeAsync("openid", Mcp);

        Assert.Equal(known.Errors, unknown.Errors);
        Assert.Equal(known.Errors, unknownWithoutStoredScopes.Errors);
        Assert.Contains("The resource is unknown.", _logger.Entries[0].Message, StringComparison.Ordinal);
        Assert.Contains("None of the requested scopes belongs to the resource.", _logger.Entries[2].Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("meetings.read", Mcp, 0)]
    [InlineData("meetings.read orders.read", Mcp, 0)]
    [InlineData("openid", Mcp, 0)]
    [InlineData("orders.read", Mcp, 1)]
    [InlineData("orders.read", "https://unknown.example.com", 1)]
    public async Task Every_scope_is_searched_only_when_the_requested_ones_leave_the_answer_open(string scopes, string resource, int searches)
    {
        await AuthorizeAsync(scopes, resource);

        await _scopes.Received(searches).HasResourceAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_exchange_may_repeat_or_leave_out_the_bound_resource()
    {
        Assert.True((await ExchangeAsync(Mcp, "openid meetings.read")).IsSuccess);
        Assert.True((await ExchangeAsync(Mcp, "openid meetings.read", Mcp)).IsSuccess);
    }

    [Theory]
    [InlineData(Mcp, Orders)]
    [InlineData(Mcp, "https://mcp.example.com/mcp/")]
    [InlineData(null, Mcp)]
    public async Task An_exchange_for_another_resource_than_the_bound_one_is_an_invalid_target(string? bound, string requested) =>
        AssertRefused(TokenErrors.InvalidTarget, await ExchangeAsync(bound, "meetings.read meetings.write", requested));

    [Fact]
    public async Task An_exchange_needs_one_scope_that_still_lists_the_bound_resource()
    {
        Assert.True((await ExchangeAsync(Mcp, "meetings.read orders.read")).IsSuccess);
        AssertRefused(TokenErrors.InvalidTarget, await ExchangeAsync(Mcp, "openid orders.read"));
        AssertRefused(TokenErrors.InvalidTarget, await ExchangeAsync(Mcp, "openid deleted.scope", Mcp));
    }

    private static void AssertRefused(string error, Result result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(error, result.Errors[0].Code);
    }

    private Task<Result> AuthorizeAsync(string scopes, params string[] resources) =>
        Service().AuthorizeAsync(ClientId, Split(scopes), resources, Cancellation);

    private Task<Result> ExchangeAsync(string? bound, string scopes, params string[] resources) =>
        Service().ExchangeAsync(ClientId, bound, Split(scopes), resources, Cancellation);

    private static string[] Split(string scopes) => scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private ResourceService Service() => new(_scopes, _logger);
}
