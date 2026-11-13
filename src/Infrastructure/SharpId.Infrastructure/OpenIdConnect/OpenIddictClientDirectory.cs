using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;
using SharpId.Application.Abstractions.Authorization;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SharpId.Infrastructure.OpenIdConnect;

internal sealed class OpenIddictClientDirectory(
    IOpenIddictApplicationManager applications,
    ILogger<OpenIddictClientDirectory> logger) : IClientDirectory
{
    public async Task<ClientInfo?> FindAsync(string clientId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(clientId);

        var application = await applications.FindByClientIdAsync(clientId, cancellationToken);

        if (application is null)
        {
            return null;
        }

        var consentType = await applications.GetConsentTypeAsync(application, cancellationToken) switch
        {
            ConsentTypes.Explicit => ConsentType.Explicit,
            ConsentTypes.Implicit => ConsentType.Implicit,
            _ => (ConsentType?)null,
        };

        if (consentType is null)
        {
            logger.LogWarning("Client {ClientId} uses a consent type SharpId does not support", clientId);

            return null;
        }

        var displayName = await applications.GetLocalizedDisplayNameAsync(application, cancellationToken);

        return new ClientInfo(clientId, string.IsNullOrWhiteSpace(displayName) ? clientId : displayName, consentType.Value);
    }
}
