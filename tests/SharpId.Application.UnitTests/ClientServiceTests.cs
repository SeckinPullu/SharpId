using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Clients;
using SharpId.Application.Common;
using SharpId.Application.Options;

namespace SharpId.Application.UnitTests;

public sealed class ClientServiceTests
{
    private readonly IClientRegistry _clients = Substitute.For<IClientRegistry>();
    private readonly IScopeRegistry _scopes = Substitute.For<IScopeRegistry>();

    public ClientServiceTests()
    {
        _clients.TryCreateAsync(Arg.Any<ClientDto>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(true);
        _clients.UpdateAsync(Arg.Any<ClientDto>(), Arg.Any<CancellationToken>()).Returns(true);
        _clients.SetSecretAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        _scopes.FindMissingAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns([]);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_confidential_client_gets_a_generated_secret_once()
    {
        var result = await Service().CreateAsync(ClientRequestValidatorTests.Worker, Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal(43, result.Value.ClientSecret?.Length);
        await _clients.Received(1).TryCreateAsync(
            Arg.Is<ClientDto>(client => client.ClientId == "worker"), result.Value.ClientSecret, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_public_client_gets_no_secret()
    {
        var result = await Service().CreateAsync(ClientRequestValidatorTests.WebClient, Cancellation);

        Assert.Null(result.Value.ClientSecret);
        Assert.Equal(ConsentType.Explicit, result.Value.Client.ConsentType);
    }

    [Fact]
    public async Task A_taken_client_id_is_a_conflict()
    {
        _clients.TryCreateAsync(Arg.Any<ClientDto>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(false);

        var result = await Service().CreateAsync(ClientRequestValidatorTests.Worker, Cancellation);

        Assert.Equal([ClientErrors.Exists], result.Errors);
        Assert.Equal(ErrorKind.Conflict, result.Errors[0].Kind);
    }

    [Fact]
    public async Task A_scope_that_does_not_exist_is_rejected_and_nothing_is_created()
    {
        _scopes.FindMissingAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(["orders.read"]);

        var result = await Service().CreateAsync(ClientRequestValidatorTests.Worker, Cancellation);

        Assert.Equal([ClientErrors.UnknownScope("orders.read")], result.Errors);
        await _clients.DidNotReceive().TryCreateAsync(Arg.Any<ClientDto>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Standard_scopes_are_not_looked_up()
    {
        await Service().CreateAsync(ClientRequestValidatorTests.WebClient, Cancellation);

        await _scopes.DidNotReceive().FindMissingAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_update_keeps_the_client_id_from_the_route()
    {
        _clients.FindAsync("web", Arg.Any<CancellationToken>()).Returns(Stored(ClientType.Public));

        var result = await Service().UpdateAsync("web", ClientRequestValidatorTests.WebClient with { ClientId = null, DisplayName = "Web" }, Cancellation);

        Assert.True(result.IsSuccess);
        await _clients.Received(1).UpdateAsync(
            Arg.Is<ClientDto>(client => client.ClientId == "web" && client.DisplayName == "Web"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_update_cannot_change_the_client_id()
    {
        _clients.FindAsync("web", Arg.Any<CancellationToken>()).Returns(Stored(ClientType.Public));

        var result = await Service().UpdateAsync("web", ClientRequestValidatorTests.WebClient with { ClientId = "other" }, Cancellation);

        Assert.Equal([ClientErrors.ClientIdChanged], result.Errors);
    }

    [Fact]
    public async Task An_update_cannot_change_the_type()
    {
        _clients.FindAsync("web", Arg.Any<CancellationToken>()).Returns(Stored(ClientType.Public));

        var result = await Service().UpdateAsync("web", ClientRequestValidatorTests.WebClient with { Type = ClientType.Confidential }, Cancellation);

        Assert.Equal([ClientErrors.TypeChanged], result.Errors);
    }

    [Fact]
    public async Task An_update_of_a_missing_client_is_not_found() =>
        Assert.Equal(ErrorKind.NotFound, (await Service().UpdateAsync("web", ClientRequestValidatorTests.WebClient, Cancellation)).Errors[0].Kind);

    [Fact]
    public async Task The_admin_client_cannot_be_changed_rotated_or_deleted()
    {
        var service = Service();

        Assert.Equal([ClientErrors.Reserved], (await service.UpdateAsync("sharpid-admin", ClientRequestValidatorTests.Worker, Cancellation)).Errors);
        Assert.Equal([ClientErrors.Reserved], (await service.RotateSecretAsync("sharpid-admin", Cancellation)).Errors);
        Assert.Equal([ClientErrors.Reserved], (await service.DeleteAsync("sharpid-admin", Cancellation)).Errors);
        await _clients.DidNotReceive().DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Rotating_replaces_a_confidential_secret()
    {
        _clients.FindAsync("worker", Arg.Any<CancellationToken>()).Returns(Stored(ClientType.Confidential) with { ClientId = "worker" });

        var result = await Service().RotateSecretAsync("worker", Cancellation);

        Assert.True(result.IsSuccess);
        await _clients.Received(1).SetSecretAsync("worker", result.Value.ClientSecret, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_public_client_has_no_secret_to_rotate()
    {
        _clients.FindAsync("web", Arg.Any<CancellationToken>()).Returns(Stored(ClientType.Public));

        Assert.Equal([ClientErrors.PublicHasNoSecret], (await Service().RotateSecretAsync("web", Cancellation)).Errors);
    }

    [Theory]
    [InlineData(-1, 50)]
    [InlineData(0, 0)]
    [InlineData(0, 201)]
    public async Task A_page_out_of_range_is_rejected(int offset, int limit) =>
        Assert.False((await Service().ListAsync(new PageRequest(offset, limit), Cancellation)).IsSuccess);

    private static ClientDto Stored(ClientType type) => new() { ClientId = "web", Type = type };

    private ClientService Service() =>
        new(_clients, _scopes, new ClientRequestValidator(new ServerOptions()), NullLogger<ClientService>.Instance);
}
