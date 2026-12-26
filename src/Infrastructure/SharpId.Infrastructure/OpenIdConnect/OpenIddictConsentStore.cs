using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenIddict.Abstractions;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Authorization;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Keeps consents as OpenIddict permanent authorizations, which tokens issued under them point to.</summary>
internal sealed class OpenIddictConsentStore(
    IOpenIddictApplicationManager applications,
    IOpenIddictAuthorizationManager authorizations,
    TimeProvider timeProvider) : IConsentStore
{
    // Part of the stored data, so it never changes. Consents without it were given for no particular resource.
    private const string ResourceProperty = "resource";

    // Also stored. The redirect URIs of a metadata client can change without anyone's doing here, so its consents name the ones they were given for.
    private const string RedirectUrisProperty = "redirect_uris_sha256";

    public async Task<string?> FindAsync(
        Guid userId, string clientId, IReadOnlyCollection<string> scopes, string? resource, CancellationToken cancellationToken = default)
    {
        var (applicationId, redirectUris) = await ReadClientAsync(clientId, cancellationToken);

        await foreach (var authorization in authorizations.FindAsync(
            subject: SubjectIdentifier.For(userId),
            client: applicationId,
            status: Statuses.Valid,
            type: AuthorizationTypes.Permanent,
            scopes: [.. scopes],
            cancellationToken: cancellationToken))
        {
            var properties = await authorizations.GetPropertiesAsync(authorization, cancellationToken);

            if (Text(properties, ResourceProperty) == resource && Text(properties, RedirectUrisProperty) == redirectUris)
            {
                return await authorizations.GetIdAsync(authorization, cancellationToken);
            }
        }

        return null;
    }

    public async Task<string> GrantAsync(
        Guid userId, string clientId, IReadOnlyCollection<string> scopes, string? resource, CancellationToken cancellationToken = default)
    {
        var (applicationId, redirectUris) = await ReadClientAsync(clientId, cancellationToken);
        var descriptor = new OpenIddictAuthorizationDescriptor
        {
            ApplicationId = applicationId,
            CreationDate = timeProvider.GetUtcNow(),
            Status = Statuses.Valid,
            Subject = SubjectIdentifier.For(userId),
            Type = AuthorizationTypes.Permanent,
        };
        descriptor.Scopes.UnionWith(scopes);

        if (resource is not null)
        {
            descriptor.Properties[ResourceProperty] = JsonSerializer.SerializeToElement(resource);
        }

        if (redirectUris is not null)
        {
            descriptor.Properties[RedirectUrisProperty] = JsonSerializer.SerializeToElement(redirectUris);
        }

        var authorization = await authorizations.CreateAsync(descriptor, cancellationToken);

        return (await authorizations.GetIdAsync(authorization, cancellationToken))!;
    }

    private static string? Text(IReadOnlyDictionary<string, JsonElement> properties, string name) =>
        properties.TryGetValue(name, out var value) ? value.GetString() : null;

    /// <summary>The client's internal ID and, for a metadata client, a fingerprint of its redirect URIs.</summary>
    private async Task<(string ApplicationId, string? RedirectUris)> ReadClientAsync(string clientId, CancellationToken cancellationToken)
    {
        var application = await applications.FindByClientIdAsync(clientId, cancellationToken)
            ?? throw new InvalidOperationException($"Client {clientId} does not exist.");

        var applicationId = (await applications.GetIdAsync(application, cancellationToken))!;

        if (!OpenIddictMetadataClientStore.IsMetadataClient(await applications.GetPropertiesAsync(application, cancellationToken)))
        {
            return (applicationId, null);
        }

        var redirectUris = await applications.GetRedirectUrisAsync(application, cancellationToken);
        var fingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', redirectUris.Order(StringComparer.Ordinal))));

        return (applicationId, Convert.ToHexStringLower(fingerprint));
    }
}
