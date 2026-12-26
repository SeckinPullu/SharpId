using Microsoft.Extensions.Logging;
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
    private readonly TestLogger<ClientService> _clientLogger = new();

    public BootstrapServiceTests()
    {
        _clients.TryCreateAsync(Arg.Any<ClientDto>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(true);
        _scopes.TryCreateAsync(Arg.Any<ScopeDto>(), Arg.Any<CancellationToken>()).Returns(true);
        _scopes.FindManyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => [.. call.Arg<IReadOnlyCollection<string>>().Select(name => new ScopeDto { Name = name })]);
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
        _scopes.FindManyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns([]);

        await Service().RunAsync(Cancellation);

        await _clients.Received(1).TryCreateAsync(Arg.Is<ClientDto>(client => client.ClientId == "worker"), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_declared_user_only_scope_is_refused_for_a_declared_client_credentials_client()
    {
        _options.Scopes.Add(new ScopeRequest { Name = "orders.read", UserOnly = true });
        _options.Clients.Add(Worker());
        _scopes.FindManyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns([]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Service().RunAsync(Cancellation));

        Assert.Contains("Bootstrap:Clients:0:Scopes Without the authorization code grant", exception.Message, StringComparison.Ordinal);
        await _scopes.DidNotReceive().TryCreateAsync(Arg.Any<ScopeDto>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_stored_client_whose_scope_became_user_only_gives_a_warning_and_the_rest_is_created(bool stored)
    {
        _options.Scopes.Add(new ScopeRequest { Name = "orders.read", UserOnly = !stored });
        _options.Clients.Add(Worker());
        _options.Clients.Add(Worker() with { ClientId = "other", Scopes = [] });
        UseStoredWorker();
        _scopes.FindManyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(stored ? [new ScopeDto { Name = "orders.read", UserOnly = true }] : []);

        await Service().RunAsync(Cancellation);

        var (level, message, _) = Assert.Single(_clientLogger.Entries);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains("worker", message, StringComparison.Ordinal);
        Assert.Contains("orders.read", message, StringComparison.Ordinal);
        await _clients.DidNotReceive().TryCreateAsync(Arg.Is<ClientDto>(client => client.ClientId == "worker"), Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await _clients.Received(1).TryCreateAsync(Arg.Is<ClientDto>(client => client.ClientId == "other"), Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await _clients.DidNotReceive().UpdateAsync(Arg.Any<ClientDto>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_missing_client_with_a_stored_user_only_scope_stops_the_bootstrap()
    {
        _options.Clients.Add(Worker());
        _scopes.FindManyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new ScopeDto { Name = "orders.read", UserOnly = true }]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Service().RunAsync(Cancellation));

        Assert.Contains("Bootstrap:Clients:0:Scopes Without the authorization code grant", exception.Message, StringComparison.Ordinal);
        Assert.Empty(_clientLogger.Entries);
        await _clients.DidNotReceive().TryCreateAsync(Arg.Any<ClientDto>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("missing.scope", "does not exist")]
    [InlineData("openid", "Without the authorization code grant")]
    public async Task Every_other_broken_rule_still_stops_the_bootstrap_for_a_stored_client(string scope, string expected)
    {
        _options.Clients.Add(Worker() with { Scopes = ["orders.read", scope] });
        UseStoredWorker();
        _scopes.FindManyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new ScopeDto { Name = "orders.read", UserOnly = true }]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Service().RunAsync(Cancellation));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_stored_scope_decides_whether_it_is_user_only_since_its_declaration_is_ignored(bool stored, bool declared)
    {
        _options.Scopes.Add(new ScopeRequest { Name = "orders.read", UserOnly = declared });
        _options.Clients.Add(Worker());
        _scopes.FindManyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new ScopeDto { Name = "orders.read", UserOnly = stored }]);

        var exception = await Record.ExceptionAsync(() => Service().RunAsync(Cancellation));

        Assert.Equal(stored, exception is InvalidOperationException);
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
        _scopes.FindManyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns([]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Service().RunAsync(Cancellation));

        Assert.Contains("Bootstrap:Clients:0:Scopes", exception.Message, StringComparison.Ordinal);
        await _clients.DidNotReceive().TryCreateAsync(Arg.Any<ClientDto>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    private void UseStoredWorker() =>
        _clients.FindAsync("worker", Arg.Any<CancellationToken>()).Returns(Worker().ToDto());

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
            _clients, _scopes, new ClientRequestValidator(new ServerOptions()), _clientLogger);
        var scopeService = new ScopeService(_scopes, _clients, new ScopeRequestValidator(new ServerOptions()));

        return new BootstrapService(_options, clientService, scopeService, NullLogger<BootstrapService>.Instance);
    }
}
