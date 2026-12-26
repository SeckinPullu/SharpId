using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.ClientMetadata;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.ClientMetadata;
using SharpId.Application.Clients;
using static OpenIddict.Abstractions.OpenIddictConstants;
using GrantTypes = SharpId.Application.Clients.GrantTypes;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Keeps metadata clients as OpenIddict applications, marked by a property that also holds their freshness.</summary>
// Every call uses a scope of its own: a fetch outlives the request that started it, and OpenIddict remembers per scope
// that a client was missing, which would hide the new one from the rest of the request.
internal sealed class OpenIddictMetadataClientStore(
    IServiceScopeFactory scopeFactory,
    ILogger<OpenIddictMetadataClientStore> logger) : IMetadataClientStore
{
    // Part of the stored data, so it never changes.
    private const string MetadataProperty = "client_metadata";
    private const int MaxInvalidationAttempts = 3;

    /// <summary>True when the application's properties mark a metadata client.</summary>
    public static bool IsMetadataClient(IReadOnlyDictionary<string, JsonElement> properties) => properties.ContainsKey(MetadataProperty);

    public async Task<StoredMetadataClient?> FindAsync(string clientId, CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();

        if (await applications.FindByClientIdAsync(clientId, cancellationToken) is not { } application)
        {
            return null;
        }

        var descriptor = new OpenIddictApplicationDescriptor();
        await applications.PopulateAsync(descriptor, application, cancellationToken);

        if (ValidityOf(descriptor) is not { } validity)
        {
            return null;
        }

        return new StoredMetadataClient(
            new ClientMetadataDocument(
                descriptor.DisplayName ?? clientId,
                [.. descriptor.RedirectUris.Select(uri => uri.OriginalString).Order(StringComparer.Ordinal)],
                descriptor.ApplicationType == ApplicationTypes.Native),
            validity.ValidatedAt,
            validity.FreshUntil)
        {
            IsInvalid = validity.Invalid,
        };
    }

    public async Task<MetadataClientSaveResult> SaveAsync(
        string clientId, StoredMetadataClient client, bool mayCreate, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);

        try
        {
            if (await TryUpdateAsync(clientId, client, cancellationToken))
            {
                return MetadataClientSaveResult.Saved;
            }

            if (!mayCreate)
            {
                return MetadataClientSaveResult.Missing;
            }

            await TryCreateAsync(clientId, client, cancellationToken);

            return MetadataClientSaveResult.Saved;
        }
        catch (ConcurrencyConflictException)
        {
            if (await FindAsync(clientId, cancellationToken) is null)
            {
                // Deleted between the read and the write, so the second attempt creates it or reports it missing.
                return await SaveAsync(clientId, client, mayCreate, cancellationToken);
            }

            // Another replica saved the client it validated at the same moment, which is as good as this one.
            logger.LogInformation("Metadata client {ClientId} was saved by another request at the same time", clientId);

            return MetadataClientSaveResult.Saved;
        }
        catch (OpenIddictExceptions.ValidationException exception)
        {
            // SQL Server compares client IDs without case, so a URL that differs from a stored one by case alone ends here.
            logger.LogWarning(exception, "Metadata client {ClientId} cannot be stored", clientId);

            return MetadataClientSaveResult.Refused;
        }
    }

    public async Task InvalidateAsync(string clientId, DateTimeOffset checkedAt, CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; attempt <= MaxInvalidationAttempts; attempt++)
        {
            try
            {
                await TryInvalidateAsync(clientId, checkedAt, cancellationToken);

                return;
            }
            catch (ConcurrencyConflictException)
            {
                // The next attempt reads what the other request wrote and decides again.
                logger.LogInformation("Metadata client {ClientId} changed while it was being marked invalid", clientId);
            }
        }
    }

    private async Task TryInvalidateAsync(string clientId, DateTimeOffset checkedAt, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();

        if (await applications.FindByClientIdAsync(clientId, cancellationToken) is not { } application)
        {
            return;
        }

        var descriptor = new OpenIddictApplicationDescriptor();
        await applications.PopulateAsync(descriptor, application, cancellationToken);

        // A copy validated since the check began is newer than the failure, so it stays.
        if (ValidityOf(descriptor) is not { Invalid: false } validity || validity.ValidatedAt >= checkedAt)
        {
            return;
        }

        descriptor.Properties[MetadataProperty] = JsonSerializer.SerializeToElement(validity with { Invalid = true });
        await OpenIddictWrites.WithConcurrencyConflictAsync(() => applications.UpdateAsync(application, descriptor, cancellationToken), "client");
    }

    private async Task<bool> TryUpdateAsync(string clientId, StoredMetadataClient client, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();

        if (await applications.FindByClientIdAsync(clientId, cancellationToken) is not { } application)
        {
            return false;
        }

        var descriptor = new OpenIddictApplicationDescriptor();
        await applications.PopulateAsync(descriptor, application, cancellationToken);
        Apply(descriptor, clientId, client);
        await OpenIddictWrites.WithConcurrencyConflictAsync(() => applications.UpdateAsync(application, descriptor, cancellationToken), "client");

        return true;
    }

    private Task<bool> TryCreateAsync(string clientId, StoredMetadataClient client, CancellationToken cancellationToken)
    {
        var descriptor = new OpenIddictApplicationDescriptor { ClientId = clientId, ClientType = ClientTypes.Public };
        Apply(descriptor, clientId, client);

        return OpenIddictWrites.TryCreateAsync<IOpenIddictApplicationManager>(
            scopeFactory,
            async manager => await manager.CreateAsync(descriptor, cancellationToken),
            async manager => await manager.FindByClientIdAsync(clientId, cancellationToken) is not null,
            cancellationToken);
    }

    private static Validity? ValidityOf(OpenIddictApplicationDescriptor descriptor) =>
        descriptor.Properties.TryGetValue(MetadataProperty, out var property) ? property.Deserialize<Validity>() : null;

    private static void Apply(OpenIddictApplicationDescriptor descriptor, string clientId, StoredMetadataClient client)
    {
        // No scopes: the configuration decides them on every request, so none may be frozen as permissions.
        OpenIddictClientRegistry.Apply(descriptor, new ClientDto
        {
            ClientId = clientId,
            DisplayName = client.Document.ClientName,
            Type = ClientType.Public,
            ConsentType = ConsentType.Explicit,
            GrantTypes = [GrantTypes.AuthorizationCode, GrantTypes.RefreshToken],
            RedirectUris = client.Document.RedirectUris,
        });

        // For a native application OpenIddict ignores the port of a loopback redirect, as RFC 8252 asks.
        descriptor.ApplicationType = client.Document.IsNative ? ApplicationTypes.Native : ApplicationTypes.Web;
        descriptor.Properties[MetadataProperty] = JsonSerializer.SerializeToElement(new Validity(client.ValidatedAt, client.FreshUntil, client.IsInvalid));
    }

    private sealed record Validity(
        [property: JsonPropertyName("validated_at")] DateTimeOffset ValidatedAt,
        [property: JsonPropertyName("fresh_until")] DateTimeOffset FreshUntil,
        [property: JsonPropertyName("invalid")] bool Invalid = false);
}
