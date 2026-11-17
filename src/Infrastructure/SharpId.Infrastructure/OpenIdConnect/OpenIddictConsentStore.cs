using OpenIddict.Abstractions;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Authorization;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Keeps consents as OpenIddict permanent authorizations, which tokens issued under them point to.</summary>
internal sealed class OpenIddictConsentStore(
    IOpenIddictApplicationManager applications,
    IOpenIddictAuthorizationManager authorizations,
    IOpenIddictTokenManager tokens,
    TimeProvider timeProvider) : IConsentStore
{
    public async Task<string?> FindAsync(
        Guid userId, string clientId, IReadOnlyCollection<string> scopes, CancellationToken cancellationToken = default)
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
            Subject = SubjectIdentifier.For(userId),
            Type = AuthorizationTypes.Permanent,
        };
        descriptor.Scopes.UnionWith(scopes);

        var authorization = await authorizations.CreateAsync(descriptor, cancellationToken);

        return (await authorizations.GetIdAsync(authorization, cancellationToken))!;
    }

    public async Task DeleteAllForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var subject = SubjectIdentifier.For(userId);

        // Read first and delete after, since each delete saves on the context the query reads through.
        foreach (var token in await ListAsync(tokens.FindBySubjectAsync(subject, cancellationToken), cancellationToken))
        {
            await tokens.DeleteAsync(token, cancellationToken);
        }

        foreach (var authorization in await ListAsync(authorizations.FindBySubjectAsync(subject, cancellationToken), cancellationToken))
        {
            await authorizations.DeleteAsync(authorization, cancellationToken);
        }
    }

    private static async Task<List<object>> ListAsync(IAsyncEnumerable<object> items, CancellationToken cancellationToken)
    {
        var list = new List<object>();

        await foreach (var item in items.WithCancellation(cancellationToken))
        {
            list.Add(item);
        }

        return list;
    }

    private async Task<string> ApplicationIdAsync(string clientId, CancellationToken cancellationToken)
    {
        var application = await applications.FindByClientIdAsync(clientId, cancellationToken)
            ?? throw new InvalidOperationException($"Client {clientId} does not exist.");

        return (await applications.GetIdAsync(application, cancellationToken))!;
    }
}
