using OpenIddict.Abstractions;
using SharpId.Application.Abstractions.Authorization;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Keeps consents as OpenIddict permanent authorizations, which tokens issued under them point to.</summary>
internal sealed class OpenIddictConsentStore(
    IOpenIddictApplicationManager applications,
    IOpenIddictAuthorizationManager authorizations,
    TimeProvider timeProvider) : IConsentStore
{
    public async Task<string?> FindAsync(
        Guid userId, string clientId, IReadOnlyCollection<string> scopes, CancellationToken cancellationToken = default)
    {
        var applicationId = await ApplicationIdAsync(clientId, cancellationToken);

        await foreach (var authorization in authorizations.FindAsync(
            subject: Subject(userId),
            client: applicationId,
            status: Statuses.Valid,
            type: AuthorizationTypes.Permanent,
            scopes: [.. scopes],
            cancellationToken: cancellationToken))
        {
            return await authorizations.GetIdAsync(authorization, cancellationToken);
        }

        return null;
    }

    public async Task<string> GrantAsync(
        Guid userId, string clientId, IReadOnlyCollection<string> scopes, CancellationToken cancellationToken = default)
    {
        var descriptor = new OpenIddictAuthorizationDescriptor
        {
            ApplicationId = await ApplicationIdAsync(clientId, cancellationToken),
            CreationDate = timeProvider.GetUtcNow(),
            Status = Statuses.Valid,
            Subject = Subject(userId),
            Type = AuthorizationTypes.Permanent,
        };
        descriptor.Scopes.UnionWith(scopes);

        var authorization = await authorizations.CreateAsync(descriptor, cancellationToken);

        return (await authorizations.GetIdAsync(authorization, cancellationToken))!;
    }

    private static string Subject(Guid userId) => userId.ToString();

    private async Task<string> ApplicationIdAsync(string clientId, CancellationToken cancellationToken)
    {
        var application = await applications.FindByClientIdAsync(clientId, cancellationToken)
            ?? throw new InvalidOperationException($"Client {clientId} does not exist.");

        return (await applications.GetIdAsync(application, cancellationToken))!;
    }
}
