namespace SharpId.Application.Abstractions.ClientMetadata;

/// <summary>Limits how many fetches for clients without a usable copy the caller of the current request can cause.</summary>
public interface IClientMetadataFetchLimiter
{
    /// <summary>Counts one fetch, or returns false with the time after which another one is possible.</summary>
    bool TryAcquire(out TimeSpan retryAfter);
}
