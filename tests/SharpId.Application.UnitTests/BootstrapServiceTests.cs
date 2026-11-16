using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Bootstrap;
using SharpId.Application.Clients;
using SharpId.Application.Options;
using SharpId.Application.Scopes;

namespace SharpId.Application.UnitTests;

public sealed class BootstrapServiceTests
{
    private const string AdminSecret = "admin-secret-of-at-least-32-characters";

    private readonly IClientRegistry _clients = Substitute.For<IClientRegistry>();
    private readonly IScopeRegistry _scopes = Substitute.For<IScopeRegistry>();
    private readonly BootstrapOptions _options = new();

    public BootstrapServiceTests()
    {
        _clients.TryCreateAsync(Arg.Any<ClientDto>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(true);
        _scopes.TryCreateAsync(Arg.Any<ScopeDto>(), Arg.Any<CancellationToken>()).Returns(true);
        _scopes.FindMissingAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns([]);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void Nothing_configured_means_no_work() =>
        Assert.False(Service().HasWork);

    [Fact]
    public async Task The_admin_secret_creates_the_admin_client_for_the_built_in_scope()
    {
        _options.AdminClientSecret = AdminSecret;

        await Service().RunAsync(Cancellation);

        await _scopes.DidNotReceive().TryCreateAsync(Arg.Any<ScopeDto>(), Arg.Any<CancellationToken>());
        await _clients.Received(1).TryCreateAsync(
            Arg.Is<ClientDto>(client => client.ClientId == "sharpid-admin" && client.Type == ClientType.Confidential
                && client.GrantTypes.SequenceEqual(new[] { GrantTypes.ClientCredentials }) && client.Scopes.SequenceEqual(new[] { "sharpid.admin" })),
            AdminSecret,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_existing_admin_client_with_another_secret_gets_the_configured_one()
    {
        _options.AdminClientSecret = AdminSecret;
        _clients.TryCreateAsync(Arg.Is<ClientDto>(client => client.ClientId == "sharpid-admin"), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        _clients.HasSecretAsync("sharpid-admin", AdminSecret, Arg.Any<CancellationToken>()).Returns(false);

        await Service().RunAsync(Cancellation);

        await _clients.Received(1).SetSecretAsync("sharpid-admin", AdminSecret, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_existing_admin_client_with_the_same_secret_is_left_alone()
    {
        _options.AdminClientSecret = AdminSecret;
        _clients.TryCreateAsync(Arg.Any<ClientDto>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(false);
        _clients.HasSecretAsync("sharpid-admin", AdminSecret, Arg.Any<CancellationToken>()).Returns(true);

        await Service().RunAsync(Cancellation);

        await _clients.DidNotReceive().SetSecretAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Declared_scopes_and_clients_are_created_with_the_configured_secret()
    {
        _options.Scopes.Add(new ScopeRequest { Name = "orders.read", Resources = ["orders-api"] });
        _options.Clients.Add(Worker());

        await Service().RunAsync(Cancellation);

        await _scopes.Received(1).TryCreateAsync(
            Arg.Is<ScopeDto>(scope => scope.Name == "orders.read" && scope.Resources.SequenceEqual(new[] { "orders-api" })),
            Arg.Any<CancellationToken>());
        await _clients.Received(1).TryCreateAsync(
            Arg.Is<ClientDto>(client => client.ClientId == "worker"), Worker().ClientSecret, Arg.Any<CancellationToken>());
        await _clients.DidNotReceive().TryCreateAsync(
            Arg.Is<ClientDto>(client => client.ClientId == "sharpid-admin"), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_declared_client_that_exists_is_left_untouched()
    {
        _options.Clients.Add(Worker());
        _clients.TryCreateAsync(Arg.Any<ClientDto>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(false);

        await Service().RunAsync(Cancellation);

        await _clients.DidNotReceive().UpdateAsync(Arg.Any<ClientDto>(), Arg.Any<CancellationToken>());
        await _clients.DidNotReceive().SetSecretAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void A_declared_client_keeps_its_secret_out_of_its_text() =>
        Assert.DoesNotContain(Worker().ClientSecret!, Worker().ToString(), StringComparison.Ordinal);

    [Fact]
    public async Task An_invalid_declared_scope_stops_the_bootstrap_before_any_write()
    {
        _options.Scopes.Add(new ScopeRequest { Name = "Orders" });
        _options.Clients.Add(Worker());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Service().RunAsync(Cancellation));

        Assert.Contains("Bootstrap:Scopes:0:Name", exception.Message, StringComparison.Ordinal);
        await _scopes.DidNotReceive().TryCreateAsync(Arg.Any<ScopeDto>(), Arg.Any<CancellationToken>());
        await _clients.DidNotReceive().TryCreateAsync(Arg.Any<ClientDto>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_declared_client_may_use_a_declared_scope_that_does_not_exist_yet()
    {
        _options.Scopes.Add(new ScopeRequest { Name = "orders.read" });
        _options.Clients.Add(Worker());
        _scopes.FindMissingAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => [.. call.Arg<IReadOnlyCollection<string>>()]);

        await Service().RunAsync(Cancellation);

        await _clients.Received(1).TryCreateAsync(Arg.Is<ClientDto>(client => client.ClientId == "worker"), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_invalid_declared_client_stops_the_bootstrap_before_the_admin_client_or_any_scope_is_written()
    {
        _options.AdminClientSecret = AdminSecret;
        _options.Scopes.Add(new ScopeRequest { Name = "orders.read" });
        _options.Clients.Add(new DeclaredClient { ClientId = "web", Type = ClientType.Public, GrantTypes = [GrantTypes.AuthorizationCode] });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Service().RunAsync(Cancellation));

        Assert.Contains("Bootstrap:Clients:0:RedirectUris", exception.Message, StringComparison.Ordinal);
        await _scopes.DidNotReceive().TryCreateAsync(Arg.Any<ScopeDto>(), Arg.Any<CancellationToken>());
        await _clients.DidNotReceive().TryCreateAsync(Arg.Any<ClientDto>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_declared_client_with_a_missing_scope_stops_the_bootstrap()
    {
        _options.Clients.Add(Worker());
        _scopes.FindMissingAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(["orders.read"]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Service().RunAsync(Cancellation));

        Assert.Contains("Bootstrap:Clients:0:Scopes", exception.Message, StringComparison.Ordinal);
        await _clients.DidNotReceive().TryCreateAsync(Arg.Any<ClientDto>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    private static DeclaredClient Worker() => new()
    {
        ClientId = "worker",
        ClientSecret = "worker-secret-of-at-least-32-characters",
        Type = ClientType.Confidential,
        GrantTypes = [GrantTypes.ClientCredentials],
        Scopes = ["orders.read"],
    };

    private BootstrapService Service()
    {
        var clientService = new ClientService(
            _clients, _scopes, new ClientRequestValidator(new ServerOptions()), NullLogger<ClientService>.Instance);
        var scopeService = new ScopeService(_scopes, _clients, new ScopeRequestValidator());

        return new BootstrapService(_options, clientService, scopeService, NullLogger<BootstrapService>.Instance);
    }
}
