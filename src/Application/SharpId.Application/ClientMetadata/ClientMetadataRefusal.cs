namespace SharpId.Application.ClientMetadata;

/// <summary>Why a metadata client's request is refused, as an OAuth error.</summary>
public sealed record ClientMetadataRefusal(string Error, string Description)
{
    /// <summary>Set when the caller caused too many fetches and may try again after this time.</summary>
    public TimeSpan? RetryAfter { get; init; }
}

public static class ClientMetadataErrors
{
    public const string InvalidClient = "invalid_client";
    public const string TemporarilyUnavailable = "temporarily_unavailable";
}
