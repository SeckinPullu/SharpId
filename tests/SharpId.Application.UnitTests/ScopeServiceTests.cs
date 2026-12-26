using NSubstitute;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Common;
using SharpId.Application.Options;
using SharpId.Application.Scopes;

namespace SharpId.Application.UnitTests;

public sealed class ScopeServiceTests
{
    private readonly IScopeRegistry _scopes = Substitute.For<IScopeRegistry>();
    private readonly IClientRegistry _clients = Substitute.For<IClientRegistry>();

    public ScopeServiceTests()
    {
        _scopes.TryCreateAsync(Arg.Any<ScopeDto>(), Arg.Any<CancellationToken>()).Returns(true);
        _scopes.DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        _scopes.ListAsync(Arg.Any<PageRequest>(), Arg.Any<CancellationToken>())
            .Returns(new Page<ScopeDto>([new ScopeDto { Name = "orders" }, new ScopeDto { Name = "billing" }], 2));
        _clients.ListUsingScopeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([]);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_list_starts_with_the_built_in_scopes_including_the_admin_scope()
    {
        var page = (await Service().ListAsync(new PageRequest(), Cancellation)).Value;

        Assert.Equal(8, page.Total);
        Assert.Equal(
            ["openid", "profile", "email", "phone", "offline_access", "sharpid.admin", "orders", "billing"],
            page.Items.Select(scope => scope.Name));
        Assert.Equal([true, true, true, true, true, true, false, false], page.Items.Select(scope => scope.BuiltIn));
        Assert.Equal(["sharpid"], page.Items[5].Resources);

        // Only the admin client gets the admin scope, and it has no user.
        Assert.Equal([true, true, true, true, true, false, false, false], page.Items.Select(scope => scope.UserOnly));
    }

    [Fact]
    public async Task A_scope_keeps_its_resources_exactly_as_given_and_is_not_user_only_by_default()
    {
        var scope = (await Service().CreateAsync(
            new ScopeRequest { Name = "meetings.read", Resources = ["https://MCP.example.com/mcp/", "https://mcp.example.com/mcp"] }, Cancellation)).Value;

        Assert.Equal(["https://MCP.example.com/mcp/", "https://mcp.example.com/mcp"], scope.Resources);
        Assert.False(scope.UserOnly);
        Assert.True((await Service().CreateAsync(new ScopeRequest { Name = "meetings.read", UserOnly = true }, Cancellation)).Value.UserOnly);
    }

    [Fact]
    public async Task A_page_past_the_built_in_scopes_reads_the_stored_ones_from_the_right_offset()
    {
        await Service().ListAsync(new PageRequest(Offset: 7, Limit: 10), Cancellation);

        await _scopes.Received(1).ListAsync(new PageRequest(1, 10), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_page_inside_the_built_in_scopes_reads_only_what_fits()
    {
        var page = (await Service().ListAsync(new PageRequest(Offset: 4, Limit: 3), Cancellation)).Value;

        Assert.Equal(["offline_access", "sharpid.admin", "orders"], page.Items.Select(scope => scope.Name));
        await _scopes.Received(1).ListAsync(new PageRequest(0, 1), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("email")]
    [InlineData("sharpid.admin")]
    public async Task A_built_in_scope_is_read_without_the_database(string name)
    {
        var scope = (await Service().GetAsync(name, Cancellation)).Value;

        Assert.True(scope.BuiltIn);
        await _scopes.DidNotReceive().FindAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_taken_name_is_a_conflict()
    {
        _scopes.TryCreateAsync(Arg.Any<ScopeDto>(), Arg.Any<CancellationToken>()).Returns(false);

        Assert.Equal([ScopeErrors.Exists], (await Service().CreateAsync(new ScopeRequest { Name = "orders" }, Cancellation)).Errors);
    }

    [Theory]
    [InlineData("openid")]
    [InlineData("sharpid.admin")]
    public async Task Built_in_scopes_cannot_change_or_be_deleted(string name)
    {
        Assert.Equal([ScopeErrors.Reserved], (await Service().UpdateAsync(name, new ScopeRequest(), Cancellation)).Errors);
        Assert.Equal([ScopeErrors.Reserved], (await Service().DeleteAsync(name, Cancellation)).Errors);
    }

    [Fact]
    public async Task A_scope_a_client_uses_cannot_be_deleted()
    {
        _scopes.FindAsync("orders", Arg.Any<CancellationToken>()).Returns(new ScopeDto { Name = "orders" });
        _clients.ListUsingScopeAsync("orders", Arg.Any<CancellationToken>()).Returns(["worker", "web"]);

        var result = await Service().DeleteAsync("orders", Cancellation);

        Assert.Equal(ErrorKind.Conflict, result.Errors[0].Kind);
        Assert.Contains("worker, web", result.Errors[0].Message, StringComparison.Ordinal);
        await _scopes.DidNotReceive().DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_unused_scope_is_deleted()
    {
        _scopes.FindAsync("orders", Arg.Any<CancellationToken>()).Returns(new ScopeDto { Name = "orders" });

        Assert.True((await Service().DeleteAsync("orders", Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task An_update_cannot_change_the_name()
    {
        _scopes.FindAsync("orders", Arg.Any<CancellationToken>()).Returns(new ScopeDto { Name = "orders" });

        Assert.Equal([ScopeErrors.NameChanged], (await Service().UpdateAsync("orders", new ScopeRequest { Name = "other" }, Cancellation)).Errors);
    }

    [Fact]
    public async Task A_missing_scope_cannot_be_updated_or_deleted()
    {
        Assert.Equal([ScopeErrors.NotFound], (await Service().UpdateAsync("orders", new ScopeRequest(), Cancellation)).Errors);
        Assert.Equal([ScopeErrors.NotFound], (await Service().DeleteAsync("orders", Cancellation)).Errors);
    }

    private ScopeService Service() => new(_scopes, _clients, new ScopeRequestValidator(new ServerOptions()));
}
