using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Clients;
using SharpId.Application.Common;
using static OpenIddict.Abstractions.OpenIddictConstants;
using GrantTypes = SharpId.Application.Clients.GrantTypes;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Maps SharpId's client model onto OpenIddict applications and their permissions.</summary>
internal sealed class OpenIddictClientRegistry(
    IOpenIddictApplicationManager applications,
    IServiceScopeFactory scopeFactory) : IClientRegistry
{
    public async Task<ClientDto?> FindAsync(string clientId, CancellationToken cancellationToken = default) =>
        await applications.FindByClientIdAsync(clientId, cancellationToken) is { } application
            ? await ToDtoAsync(application, cancellationToken)
            : null;

    public async Task<Page<ClientDto>> ListAsync(PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        var items = new List<ClientDto>();

        await foreach (var application in applications.ListAsync(page.Limit, page.Offset, cancellationToken))
        {
            items.Add(await ToDtoAsync(application, cancellationToken));
        }

        return new Page<ClientDto>(items, checked((int)await applications.CountAsync(cancellationToken)));
    }

    public async Task<bool> TryCreateAsync(ClientDto client, string? secret, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);

        if (await applications.FindByClientIdAsync(client.ClientId, cancellationToken) is not null)
        {
            return false;
        }

        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = client.ClientId,
            ClientSecret = secret,
            ClientType = client.Type == ClientType.Confidential ? ClientTypes.Confidential : ClientTypes.Public,
        };
        Apply(descriptor, client);

        return await OpenIddictWrites.TryCreateAsync<IOpenIddictApplicationManager>(
            scopeFactory,
            async manager => await manager.CreateAsync(descriptor, cancellationToken),
            async manager => await manager.FindByClientIdAsync(client.ClientId, cancellationToken) is not null,
            cancellationToken);
    }

    public async Task<bool> UpdateAsync(ClientDto client, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);

        if (await applications.FindByClientIdAsync(client.ClientId, cancellationToken) is not { } application)
        {
            return false;
        }

        // Starting from the stored values keeps the type, the secret and anything SharpId does not manage.
        var descriptor = new OpenIddictApplicationDescriptor();
        await applications.PopulateAsync(descriptor, application, cancellationToken);
        Apply(descriptor, client);

        await OpenIddictWrites.WithConcurrencyConflictAsync(() => applications.UpdateAsync(application, descriptor, cancellationToken), "client");

        return true;
    }

    public async Task<bool> HasSecretAsync(string clientId, string secret, CancellationToken cancellationToken = default) =>
        await applications.FindByClientIdAsync(clientId, cancellationToken) is { } application
        && await applications.ValidateClientSecretAsync(application, secret, cancellationToken);

    public async Task<bool> SetSecretAsync(string clientId, string secret, CancellationToken cancellationToken = default)
    {
        if (await applications.FindByClientIdAsync(clientId, cancellationToken) is not { } application)
        {
            return false;
        }

        await OpenIddictWrites.WithConcurrencyConflictAsync(() => applications.UpdateAsync(application, secret, cancellationToken), "client");

        return true;
    }

    public async Task<bool> DeleteAsync(string clientId, CancellationToken cancellationToken = default)
    {
        if (await applications.FindByClientIdAsync(clientId, cancellationToken) is not { } application)
        {
            return false;
        }

        // The EF Core store deletes the application's authorizations and tokens with it.
        await OpenIddictWrites.WithConcurrencyConflictAsync(() => applications.DeleteAsync(application, cancellationToken), "client");

        return true;
    }

    public async Task<IReadOnlyList<string>> ListUsingScopeAsync(string scope, CancellationToken cancellationToken = default)
    {
        var clientIds = new List<string>();

        await foreach (var application in applications.ListAsync(count: null, offset: null, cancellationToken))
        {
            if (await applications.HasPermissionAsync(application, Permissions.Prefixes.Scope + scope, cancellationToken))
            {
                clientIds.Add((await applications.GetClientIdAsync(application, cancellationToken))!);
            }
        }

        return clientIds;
    }

    /// <summary>Writes everything but the ID, type and secret onto the descriptor.</summary>
    internal static void Apply(OpenIddictApplicationDescriptor descriptor, ClientDto client)
    {
        var authorizationCode = client.GrantTypes.Contains(GrantTypes.AuthorizationCode);

        descriptor.DisplayName = client.DisplayName;
        descriptor.ConsentType = client.ConsentType == ConsentType.Implicit ? ConsentTypes.Implicit : ConsentTypes.Explicit;
        descriptor.Permissions.Clear();
        descriptor.Requirements.Clear();
        descriptor.RedirectUris.Clear();
        descriptor.PostLogoutRedirectUris.Clear();

        descriptor.Permissions.Add(Permissions.Endpoints.Token);

        if (authorizationCode)
        {
            descriptor.Permissions.UnionWith(
                [Permissions.Endpoints.Authorization, Permissions.Endpoints.EndSession, Permissions.ResponseTypes.Code]);
            descriptor.Requirements.Add(Requirements.Features.ProofKeyForCodeExchange);
        }

        descriptor.Permissions.UnionWith(client.GrantTypes.Select(grantType => Permissions.Prefixes.GrantType + grantType));
        descriptor.Permissions.UnionWith(client.Scopes.Select(scope => Permissions.Prefixes.Scope + scope));
        descriptor.RedirectUris.UnionWith(client.RedirectUris.Select(uri => new Uri(uri, UriKind.Absolute)));
        descriptor.PostLogoutRedirectUris.UnionWith(client.PostLogoutRedirectUris.Select(uri => new Uri(uri, UriKind.Absolute)));
    }

    private async Task<ClientDto> ToDtoAsync(object application, CancellationToken cancellationToken)
    {
        var descriptor = new OpenIddictApplicationDescriptor();
        await applications.PopulateAsync(descriptor, application, cancellationToken);

        return new ClientDto
        {
            ClientId = descriptor.ClientId!,
            DisplayName = descriptor.DisplayName,
            Type = descriptor.ClientType == ClientTypes.Confidential ? ClientType.Confidential : ClientType.Public,
            ConsentType = descriptor.ConsentType == ConsentTypes.Implicit ? ConsentType.Implicit : ConsentType.Explicit,
            GrantTypes = [.. GrantTypes.All.Where(grantType => descriptor.Permissions.Contains(Permissions.Prefixes.GrantType + grantType))],
            Scopes = [.. Stripped(descriptor.Permissions, Permissions.Prefixes.Scope)],
            RedirectUris = [.. descriptor.RedirectUris.Select(uri => uri.OriginalString).Order(StringComparer.Ordinal)],
            PostLogoutRedirectUris = [.. descriptor.PostLogoutRedirectUris.Select(uri => uri.OriginalString).Order(StringComparer.Ordinal)],
            MetadataClient = OpenIddictMetadataClientStore.IsMetadataClient(descriptor.Properties),
        };
    }

    private static IEnumerable<string> Stripped(IEnumerable<string> permissions, string prefix) =>
        permissions
            .Where(permission => permission.StartsWith(prefix, StringComparison.Ordinal))
            .Select(permission => permission[prefix.Length..])
            .Order(StringComparer.Ordinal);

}
