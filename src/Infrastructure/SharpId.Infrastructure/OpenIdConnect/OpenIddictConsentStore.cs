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

    public async Task<string?> FindAsync(
        Guid userId, string clientId, IReadOnlyCollection<string> scopes, string? resource, CancellationToken cancellationToken = default)
    {
        var applicationId = await ApplicationIdAsync(clientId, cancellationToken);

        await foreach (var authorization in authorizations.FindAsync(
            subject: SubjectIdentifier.For(userId),
            client: applicationId,
            status: Statuses.Valid,
            type: AuthorizationTypes.Permanent,
            scopes: [.. scopes],
            cancellationToken: cancellationToken))
        {
            var properties = await authorizations.GetPropertiesAsync(authorization, cancellationToken);
            var granted = properties.TryGetValue(ResourceProperty, out var value) ? value.GetString() : null;

            if (granted == resource)
            {
                return await authorizations.GetIdAsync(authorization, cancellationToken);
            }
        }

        return null;
    }

    public async Task<string> GrantAsync(
        Guid userId, string clientId, IReadOnlyCollection<string> scopes, string? resource, CancellationToken cancellationToken = default)
    {
        var descriptor = new OpenIddictAuthorizationDescriptor
        {
            ApplicationId = await ApplicationIdAsync(clientId, cancellationToken),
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

        var authorization = await authorizations.CreateAsync(descriptor, cancellationToken);

        return (await authorizations.GetIdAsync(authorization, cancellationToken))!;
    }

    private async Task<string> ApplicationIdAsync(string clientId, CancellationToken cancellationToken)
    {
        var application = await applications.FindByClientIdAsync(clientId, cancellationToken)
            ?? throw new InvalidOperationException($"Client {clientId} does not exist.");

        return (await applications.GetIdAsync(application, cancellationToken))!;
    }
}
