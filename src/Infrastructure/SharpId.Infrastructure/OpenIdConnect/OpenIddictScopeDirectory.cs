using OpenIddict.Abstractions;
using SharpId.Application.Abstractions.Authorization;

namespace SharpId.Infrastructure.OpenIdConnect;

internal sealed class OpenIddictScopeDirectory(IOpenIddictScopeManager scopes) : IScopeDirectory
{
    public async Task<ScopeInfo?> FindAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        if (await scopes.FindByNameAsync(name, cancellationToken) is not { } scope)
        {
            return null;
        }

        return new ScopeInfo(
            name,
            await scopes.GetDisplayNameAsync(scope, cancellationToken),
            await scopes.GetDescriptionAsync(scope, cancellationToken));
    }
}
