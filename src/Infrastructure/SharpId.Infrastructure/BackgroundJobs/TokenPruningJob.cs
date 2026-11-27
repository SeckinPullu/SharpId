using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;
using SharpId.Application.Abstractions.Persistence;

namespace SharpId.Infrastructure.BackgroundJobs;

/// <summary>Deletes tokens and ad-hoc authorizations that are no longer valid, and expired user tokens; permanent consents stay.</summary>
internal sealed class TokenPruningJob(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<TokenPruningJob> logger) : IBackgroundJob
{
    public const string JobName = "token-pruning";

    /// <summary>Entries younger than this stay, so a redeemed refresh token reused soon after is still recognized and revokes its chain.</summary>
    internal static readonly TimeSpan MinimumAge = TimeSpan.FromDays(1);

    internal const int BatchSize = 1_000;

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

        var userTokens = await PruneUserTokensAsync(threshold, cancellationToken);

        logger.LogInformation(
            "Pruned {TokenCount} tokens, {AuthorizationCount} authorizations and {UserTokenCount} user tokens", tokens, authorizations, userTokens);
    }

    private async Task<long> PruneUserTokensAsync(DateTimeOffset threshold, CancellationToken cancellationToken)
    {
        var removed = 0L;
        int count;

        do
        {
            count = await RemoveUserTokenBatchAsync(threshold, cancellationToken);
            removed += count;
        }
        while (count == BatchSize);

        return removed;
    }

    // A scope per batch keeps the change tracker small however many rows there are.
    private async Task<int> RemoveUserTokenBatchAsync(DateTimeOffset threshold, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IUserTokenRepository>();
        var expired = await repository.ListExpiredBeforeAsync(threshold, BatchSize, cancellationToken);

        if (expired.Count == 0)
        {
            return 0;
        }

        foreach (var token in expired)
        {
            repository.Remove(token);
        }

        try
        {
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
        }
        // A user re-issued or used one of these tokens meanwhile; the next run prunes what is still expired.
        catch (ConcurrencyConflictException)
        {
            logger.LogInformation("Pruning user tokens stopped for this run, since one of them changed meanwhile");

            return 0;
        }

        return expired.Count;
    }
}
