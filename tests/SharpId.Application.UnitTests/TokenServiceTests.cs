using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Authorization;
using SharpId.Domain.Entities;

namespace SharpId.Application.UnitTests;

public sealed class TokenServiceTests
{
    private const string ClientId = "web";

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();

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
    public void Only_the_admin_client_can_request_the_admin_scope()
    {
        var service = Service();

        Assert.Equal(TokenErrors.InvalidScope, service.AuthorizeClient("worker", [AdminApi.Scope]).Errors[0].Code);
        Assert.True(service.AuthorizeClient(AdminApi.ClientId, [AdminApi.Scope]).IsSuccess);
    }

    [Fact]
    public void Client_credentials_keep_the_requested_api_scopes()
    {
        var result = Service().AuthorizeClient("worker", ["orders.read", "orders.write"]);

        Assert.True(result.IsSuccess);
        Assert.Equal(["orders.read", "orders.write"], result.Value);
    }

    [Theory]
    [InlineData(StandardScopes.OpenId)]
    [InlineData(StandardScopes.Email)]
    [InlineData(StandardScopes.Profile)]
    [InlineData(StandardScopes.Phone)]
    [InlineData(StandardScopes.OfflineAccess)]
    public void Client_credentials_cannot_request_user_scopes(string scope)
    {
        var result = Service().AuthorizeClient("worker", ["orders.read", scope]);

        Assert.False(result.IsSuccess);
        Assert.Equal(TokenErrors.InvalidScope, result.Errors[0].Code);
        Assert.Contains(scope, result.Errors[0].Message, StringComparison.Ordinal);
    }

    private TokenService Service() => new(_users, NullLogger<TokenService>.Instance);
}
