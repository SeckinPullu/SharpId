namespace SharpId.Application.Abstractions.ClientMetadata;

/// <summary>Fetches client metadata documents without following redirects or reaching special-use addresses.</summary>
public interface IClientMetadataFetcher
{
    /// <summary>One bounded request; every way it can fail is an outcome, not an exception.</summary>
    Task<ClientMetadataFetch> FetchAsync(Uri url, CancellationToken cancellationToken = default);
}

/// <summary>What came of a fetch.</summary>
public sealed record ClientMetadataFetch(ClientMetadataFetchOutcome Outcome)
{
    /// <summary>The HTTP status when the host answered.</summary>
    public int StatusCode { get; init; }

    /// <summary>The body of a 200 answer.</summary>
    public ReadOnlyMemory<byte> Body { get; init; }

    public HttpCacheHeaders Cache { get; init; } = new();
}

public enum ClientMetadataFetchOutcome
{
    /// <summary>The host answered with a status and, for 200, a body within the size limit.</summary>
    Answered,

    /// <summary>The body is larger than SharpId reads.</summary>
    TooLarge,

    /// <summary>The host resolves to an address SharpId never connects to.</summary>
    AddressRefused,

    /// <summary>No answer in time, or DNS, the connection or TLS failed.</summary>
    Unreachable,
}

/// <summary>The headers that say how long an answer stays fresh.</summary>
public sealed record HttpCacheHeaders
{
    public bool NoStore { get; init; }

    public bool NoCache { get; init; }

    public TimeSpan? MaxAge { get; init; }

    public TimeSpan? Age { get; init; }

    public DateTimeOffset? Expires { get; init; }

    public DateTimeOffset? Date { get; init; }
}
