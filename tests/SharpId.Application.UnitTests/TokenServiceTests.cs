using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Authorization;
using SharpId.Application.Scopes;
using SharpId.Domain.Entities;

namespace SharpId.Application.UnitTests;

public sealed class TokenServiceTests
{
    private const string ClientId = "web";

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IScopeRegistry _scopes = Substitute.For<IScopeRegistry>();

    public TokenServiceTests() =>
        _scopes.FindManyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns([]);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_exchange_returns_the_claims_the_user_has_now()
    {
        var user = TestUsers.With("Ada", "Lovelace");
        _users.FindWithRolesAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);

        var claims = await Service().ExchangeForUserAsync(user.Id, ClientId, [StandardScopes.OpenId, StandardScopes.Profile], Cancellation);

        Assert.NotNull(claims);
        Assert.Contains(claims.IdentityClaims, claim => claim is { Type: UserClaims.GivenName, Value: "Ada" });
        Assert.DoesNotContain(claims.IdentityClaims, claim => claim.Type == UserClaims.Email);
    }

    [Fact]
    public async Task An_exchange_returns_the_roles_the_user_holds_now_in_name_order()
    {
        var user = TestUsers.With(roles: ["writer", "admin"]);
        _users.FindWithRolesAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);

        var claims = await Service().ExchangeForUserAsync(user.Id, ClientId, [StandardScopes.OpenId], Cancellation);

        Assert.Equal(["admin", "writer"], claims!.Roles);
    }

    [Fact]
    public async Task An_exchange_for_an_inactive_user_is_refused()
    {
        var user = TestUsers.With(active: false);
        _users.FindWithRolesAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);

        Assert.Null(await Service().ExchangeForUserAsync(user.Id, ClientId, [StandardScopes.OpenId], Cancellation));
    }

    [Fact]
    public async Task An_exchange_for_a_deleted_user_is_refused()
    {
        _users.FindWithRolesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((User?)null);

        Assert.Null(await Service().ExchangeForUserAsync(Guid.NewGuid(), ClientId, [StandardScopes.OpenId], Cancellation));
    }

    [Fact]
    public async Task Only_the_admin_client_can_request_the_admin_scope()
    {
        var service = Service();

        Assert.Equal(TokenErrors.InvalidScope, (await service.AuthorizeClientAsync("worker", [AdminApi.Scope], Cancellation)).Errors[0].Code);
        Assert.True((await service.AuthorizeClientAsync(AdminApi.ClientId, [AdminApi.Scope], Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task Client_credentials_keep_the_requested_api_scopes()
    {
        var result = await Service().AuthorizeClientAsync("worker", ["orders.read", "orders.write"], Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal(["orders.read", "orders.write"], result.Value);
    }

    [Theory]
    [InlineData(StandardScopes.OpenId)]
    [InlineData(StandardScopes.Email)]
    [InlineData(StandardScopes.Profile)]
    [InlineData(StandardScopes.Phone)]
    [InlineData(StandardScopes.OfflineAccess)]
    public async Task Client_credentials_cannot_request_user_scopes(string scope)
    {
        var result = await Service().AuthorizeClientAsync("worker", ["orders.read", scope], Cancellation);

        Assert.False(result.IsSuccess);
        Assert.Equal(TokenErrors.InvalidScope, result.Errors[0].Code);
        Assert.Contains(scope, result.Errors[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Client_credentials_cannot_request_a_user_only_scope()
    {
        _scopes.FindManyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new ScopeDto { Name = "orders.read" }, new ScopeDto { Name = "meetings.read", UserOnly = true }]);

        var result = await Service().AuthorizeClientAsync("worker", ["orders.read", "meetings.read"], Cancellation);

        Assert.Equal(TokenErrors.InvalidScope, result.Errors[0].Code);
        Assert.Equal("Client credentials cannot request meetings.read.", result.Errors[0].Message);
    }

    private TokenService Service() => new(_users, _scopes, NullLogger<TokenService>.Instance);
}
