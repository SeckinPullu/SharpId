using OpenIddict.Abstractions;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Authorization;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Finds a user's OpenIddict tokens and authorizations by subject.</summary>
internal sealed class OpenIddictUserGrantStore(
    IOpenIddictAuthorizationManager authorizations,
    IOpenIddictTokenManager tokens) : IUserGrantStore
{
    public async Task DeleteAllAsync(Guid userId, CancellationToken cancellationToken = default)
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

    public async Task RevokeTokensAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var subject = SubjectIdentifier.For(userId);

        // OpenIddict's stores revoke in sets themselves (ADR-0001). Revoked ad-hoc authorizations take their tokens with them,
        // while permanent consents stay valid, so the user is not asked to consent again.
        await tokens.RevokeBySubjectAsync(subject, cancellationToken);
        await authorizations.RevokeAsync(subject, client: null, Statuses.Valid, AuthorizationTypes.AdHoc, cancellationToken);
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
}
