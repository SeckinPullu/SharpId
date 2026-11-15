using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;

namespace SharpId.Infrastructure.BackgroundJobs;

/// <summary>Deletes tokens and ad-hoc authorizations that are no longer valid; permanent consents stay.</summary>
internal sealed class TokenPruningJob(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<TokenPruningJob> logger) : IBackgroundJob
{
    public const string JobName = "token-pruning";

    /// <summary>Entries younger than this stay, so a redeemed refresh token reused soon after is still recognized and revokes its chain.</summary>
    internal static readonly TimeSpan MinimumAge = TimeSpan.FromDays(1);

    public string Name => JobName;

    public TimeSpan Interval => TimeSpan.FromHours(1);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var threshold = timeProvider.GetUtcNow() - MinimumAge;

        // OpenIddict's stores delete in sets themselves (ADR-0001).
        var tokens = await scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>().PruneAsync(threshold, cancellationToken);
        var authorizations = await scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>()
            .PruneAsync(threshold, cancellationToken);

        logger.LogInformation("Pruned {TokenCount} tokens and {AuthorizationCount} authorizations", tokens, authorizations);
    }
}
