using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Common;

namespace SharpId.Application.Authorization;

/// <summary>Decides which resource a client may name in a request (RFC 8707), always from the scopes as they are now.</summary>
public sealed class ResourceService(IScopeRegistry registry, ILogger<ResourceService> logger)
{
    // One text for the client, so it does not tell which resources are registered; the log has the reason.
    private const string NotAvailable = "The resource is not available for the requested scopes.";

    /// <summary>Accepts the resource of a new grant only when every stored scope it asks for, and at least one, lists it.</summary>
    public async Task<Result> AuthorizeAsync(
        string clientId, IReadOnlyCollection<string> scopes, IReadOnlyCollection<string> resources, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(resources);

        if (resources.Count == 0)
        {
            return Result.Success();
        }

        if (resources.Count > 1)
        {
            return Refuse(clientId, TokenErrors.InvalidTarget, "Only one resource can be requested.");
        }

        var resource = resources.Single();
        var stored = await registry.FindManyAsync(scopes, cancellationToken);

        // Without this a client could get a token for an API none of its scopes belongs to.
        if (stored.Count == 0)
        {
            return Refuse(clientId, TokenErrors.InvalidTarget, NotAvailable, "None of the requested scopes belongs to the resource.");
        }

        var others = stored.Where(scope => !scope.Resources.Contains(resource, StringComparer.Ordinal)).Select(scope => scope.Name).ToList();

        if (others.Count == 0)
        {
            return Result.Success();
        }

        // A scope that lists the resource already shows that it is known.
        return others.Count < stored.Count || await registry.HasResourceAsync(resource, cancellationToken)
            ? Refuse(clientId, TokenErrors.InvalidScope, $"These scopes do not belong to the requested resource: {string.Join(", ", others)}.")
            : Refuse(clientId, TokenErrors.InvalidTarget, NotAvailable, "The resource is unknown.");
    }

    /// <summary>Accepts a code or refresh token exchange only for the resource its grant is bound to, while a scope still lists it.</summary>
    public async Task<Result> ExchangeAsync(
        string clientId,
        string? boundResource,
        IReadOnlyCollection<string> scopes,
        IReadOnlyCollection<string> resources,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(resources);

        if (resources.Count > 1 || resources.Any(resource => resource != boundResource))
        {
            return Refuse(clientId, TokenErrors.InvalidTarget, "The resource is not the one the authorization was granted for.");
        }

        if (boundResource is null)
        {
            return Result.Success();
        }

        var stored = await registry.FindManyAsync(scopes, cancellationToken);

        return stored.Any(scope => scope.Resources.Contains(boundResource, StringComparer.Ordinal))
            ? Result.Success()
            : Refuse(clientId, TokenErrors.InvalidTarget, "None of the granted scopes belongs to the resource any more.");
    }

    private Result Refuse(string clientId, string error, string description, string? reason = null)
    {
        logger.LogInformation("Resource requested by client {ClientId} refused with {Error}: {Reason}", clientId, error, reason ?? description);

        return Result.Failure(new Error(error, description));
    }
}
