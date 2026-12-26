using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.ClientMetadata;
using SharpId.Application.Authorization;
using SharpId.Application.Options;

namespace SharpId.Application.ClientMetadata;

/// <summary>Decides on every request whether a metadata client may go on, fetching and storing its document when needed.</summary>
public sealed class ClientMetadataService(
    ClientMetadataOptions options,
    IMetadataClientStore store,
    IClientMetadataFetcher fetcher,
    IClientMetadataFetchLimiter limiter,
    TimeProvider timeProvider,
    ILogger<ClientMetadataService> logger)
{
    /// <summary>How long after its last validation a stored client survives temporary failures of its host.</summary>
    internal static readonly TimeSpan StaleLifetime = TimeSpan.FromHours(24);

    /// <summary>How long a usable stored client is served without another attempt after a temporary failure.</summary>
    internal static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(1);

    // Compared by reference, so an authorize request can tell it from every other refusal.
    private static readonly ClientMetadataRefusal UnknownClient = new(ClientMetadataErrors.InvalidClient, "The client is unknown.");

    private const int TooManyRequests = 429;
    private const int FirstServerError = 500;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Task<ClientMetadataRefusal?>> _running = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _failures = new(StringComparer.Ordinal);

    /// <summary>Accepts the client at the authorize endpoint with null, fetching its document when no fresh copy is stored.</summary>
    public async Task<ClientMetadataRefusal?> AuthorizeAsync(string clientId, CancellationToken cancellationToken = default)
    {
        if (CheckPolicy(clientId, out var url) is { } refusal)
        {
            return refusal;
        }

        var stored = await store.FindAsync(clientId, cancellationToken);

        if (stored is not null && IsUsableWithoutFetch(clientId, stored))
        {
            return null;
        }

        var hasUsableCopy = stored is not null && IsUsable(stored, timeProvider.GetUtcNow());
        var result = await FetchOnceAsync(clientId, url!, mayCreate: true, counts: !hasUsableCopy, cancellationToken);

        // The request joined a fetch of the token endpoint, which does not create a client that was deleted meanwhile.
        while (ReferenceEquals(result, UnknownClient))
        {
            result = await FetchOnceAsync(clientId, url!, mayCreate: true, counts: true, cancellationToken);
        }

        return result;
    }

    /// <summary>Accepts the client at the token endpoint with null; a client that is not stored has no grant to exchange.</summary>
    public async Task<ClientMetadataRefusal?> ExchangeAsync(string clientId, CancellationToken cancellationToken = default)
    {
        if (CheckPolicy(clientId, out var url) is { } refusal)
        {
            return refusal;
        }

        if (await store.FindAsync(clientId, cancellationToken) is not { } stored)
        {
            logger.LogInformation("Metadata client {ClientId} is not stored, so it cannot use the token endpoint", clientId);

            return UnknownClient;
        }

        return IsUsableWithoutFetch(clientId, stored)
            ? null
            : await FetchOnceAsync(clientId, url!, mayCreate: false, counts: false, cancellationToken);
    }

    /// <summary>Accepts scopes a request names only while the configuration lists them.</summary>
    public ClientMetadataRefusal? CheckRequestedScopes(string clientId, IEnumerable<string> scopes) =>
        CheckScopes(clientId, scopes, TokenErrors.InvalidScope, "The client cannot request these scopes: ");

    /// <summary>Accepts the scopes of an earlier grant only while the configuration still lists them all.</summary>
    // Ending the grant makes the client ask the user again, instead of keeping or silently shrinking what it was given.
    public ClientMetadataRefusal? CheckGrantedScopes(string clientId, IEnumerable<string> scopes) =>
        CheckScopes(clientId, scopes, TokenErrors.InvalidGrant, "The grant contains scopes the client can no longer have: ");

    private ClientMetadataRefusal? CheckScopes(string clientId, IEnumerable<string> scopes, string error, string description)
    {
        var refused = string.Join(", ", scopes.Where(scope => !options.AllowsScope(scope)));

        if (refused.Length == 0)
        {
            return null;
        }

        logger.LogInformation("Metadata client {ClientId} refused with {Error} for the scopes {Scopes}", clientId, error, refused);

        return new ClientMetadataRefusal(error, description + refused + ".");
    }

    // The configuration is read on every request, so stored clients stop as soon as it excludes them.
    private ClientMetadataRefusal? CheckPolicy(string clientId, out Uri? url)
    {
        // Nothing before the URL check may log the value, which could be any text.
        if (!options.Enabled)
        {
            url = null;
            logger.LogInformation("Request with a client metadata URL refused, because client metadata documents are off");

            return new ClientMetadataRefusal(
                ClientMetadataErrors.InvalidClient, "This server does not accept a client metadata URL as client_id.");
        }

        if (!ClientMetadataUrl.TryParse(clientId, out url))
        {
            logger.LogInformation("Request with a malformed client metadata URL refused");

            return new ClientMetadataRefusal(
                ClientMetadataErrors.InvalidClient,
                $"The client_id must be a canonical https URL of at most {ClientMetadataUrl.MaxLength} characters with a path and without a query, fragment or user info.");
        }

        if (!options.AllowsHost(url))
        {
            logger.LogInformation("Metadata client {ClientId} refused, because its host is not allowed", clientId);

            return new ClientMetadataRefusal(ClientMetadataErrors.InvalidClient, "The host of the client_id is not allowed on this server.");
        }

        return null;
    }

    private bool IsUsableWithoutFetch(string clientId, StoredMetadataClient stored)
    {
        var now = timeProvider.GetUtcNow();

        return IsUsable(stored, now)
            && (now < stored.FreshUntil || (_failures.TryGetValue(clientId, out var failedAt) && now < failedAt + RetryInterval));
    }

    /// <summary>True while the copy may serve when its host fails temporarily.</summary>
    private static bool IsUsable(StoredMetadataClient stored, DateTimeOffset now) =>
        !stored.IsInvalid && now < stored.ValidatedAt + StaleLifetime;

    /// <summary>Joins the running fetch of the URL or starts one, which a caller that gives up does not cancel for the others.</summary>
    private async Task<ClientMetadataRefusal?> FetchOnceAsync(
        string clientId, Uri url, bool mayCreate, bool counts, CancellationToken cancellationToken)
    {
        Task<ClientMetadataRefusal?>? running;

        lock (_gate)
        {
            if (!_running.TryGetValue(clientId, out running))
            {
                // Only the request that starts a fetch counts, and only while no usable copy bounds how often that happens.
                if (counts && !limiter.TryAcquire(out var retryAfter))
                {
                    logger.LogInformation("Fetching the metadata of client {ClientId} refused by the rate limit", clientId);

                    return new ClientMetadataRefusal(
                        ClientMetadataErrors.TemporarilyUnavailable, "Too many client metadata documents were requested. Try again later.")
                    {
                        RetryAfter = retryAfter,
                    };
                }

                running = Task.Run(() => FetchAndForgetAsync(clientId, url, mayCreate), CancellationToken.None);
                _running.Add(clientId, running);
            }
        }

        return await running.WaitAsync(cancellationToken);
    }

    private async Task<ClientMetadataRefusal?> FetchAndForgetAsync(string clientId, Uri url, bool mayCreate)
    {
        try
        {
            return await FetchAsync(clientId, url, mayCreate);
        }
        finally
        {
            lock (_gate)
            {
                _running.Remove(clientId);
            }
        }
    }

    private async Task<ClientMetadataRefusal?> FetchAsync(string clientId, Uri url, bool mayCreate)
    {
        // An earlier fetch or another replica may have stored a fresh copy since the request looked.
        var stored = await store.FindAsync(clientId);

        if (stored is not null && IsUsableWithoutFetch(clientId, stored))
        {
            return null;
        }

        if (stored is null && !mayCreate)
        {
            return UnknownClient;
        }

        var checkedAt = timeProvider.GetUtcNow();
        var fetch = await fetcher.FetchAsync(url);
        var now = timeProvider.GetUtcNow();

        if (IsTemporary(fetch))
        {
            return OnTemporaryFailure(clientId, stored, fetch, now);
        }

        _failures.TryRemove(clientId, out _);

        if (fetch.Outcome != ClientMetadataFetchOutcome.Answered || fetch.StatusCode != 200)
        {
            logger.LogWarning(
                "Metadata of client {ClientId} refused: {Outcome} with status {StatusCode}", clientId, fetch.Outcome, fetch.StatusCode);
            await InvalidateAsync(clientId, stored, checkedAt);

            return new ClientMetadataRefusal(ClientMetadataErrors.InvalidClient, "The client metadata document could not be retrieved.");
        }

        var document = ClientMetadataParser.Parse(clientId, fetch.Body);

        if (!document.IsSuccess)
        {
            logger.LogWarning("Metadata of client {ClientId} refused: {Reason}", clientId, document.Errors[0].Message);
            await InvalidateAsync(clientId, stored, checkedAt);

            return new ClientMetadataRefusal(ClientMetadataErrors.InvalidClient, document.Errors[0].Message);
        }

        var client = new StoredMetadataClient(document.Value, now, now + ClientMetadataFreshness.LifetimeOf(fetch.Cache, now));

        switch (await store.SaveAsync(clientId, client, mayCreate))
        {
            case MetadataClientSaveResult.Missing:
                logger.LogInformation("Metadata client {ClientId} was deleted while its document was fetched", clientId);

                return UnknownClient;

            case MetadataClientSaveResult.Refused:
                return new ClientMetadataRefusal(ClientMetadataErrors.InvalidClient, "The client cannot be stored.");

            default:
                logger.LogInformation("Metadata of client {ClientId} validated, fresh until {FreshUntil}", clientId, client.FreshUntil);

                return null;
        }
    }

    // Stored, so that no replica falls back to the copy when the host fails temporarily afterwards.
    private Task InvalidateAsync(string clientId, StoredMetadataClient? stored, DateTimeOffset checkedAt) =>
        stored is { IsInvalid: false } ? store.InvalidateAsync(clientId, checkedAt) : Task.CompletedTask;

    private ClientMetadataRefusal? OnTemporaryFailure(
        string clientId, StoredMetadataClient? stored, ClientMetadataFetch fetch, DateTimeOffset now)
    {
        if (stored is not null && IsUsable(stored, now))
        {
            _failures[clientId] = now;
            logger.LogWarning(
                "Metadata of client {ClientId} is unavailable ({Outcome}, status {StatusCode}); the copy validated at {ValidatedAt} stays in use",
                clientId,
                fetch.Outcome,
                fetch.StatusCode,
                stored.ValidatedAt);

            return null;
        }

        logger.LogWarning(
            "Metadata of client {ClientId} is unavailable ({Outcome}, status {StatusCode}) and no usable copy is stored",
            clientId,
            fetch.Outcome,
            fetch.StatusCode);

        return new ClientMetadataRefusal(
            ClientMetadataErrors.TemporarilyUnavailable, "The client metadata document is temporarily unavailable. Try again later.");
    }

    private static bool IsTemporary(ClientMetadataFetch fetch) =>
        fetch.Outcome == ClientMetadataFetchOutcome.Unreachable
        || (fetch.Outcome == ClientMetadataFetchOutcome.Answered && fetch.StatusCode is TooManyRequests or >= FirstServerError);
}
