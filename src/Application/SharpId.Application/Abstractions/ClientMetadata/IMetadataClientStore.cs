using SharpId.Application.ClientMetadata;

namespace SharpId.Application.Abstractions.ClientMetadata;

/// <summary>Stores metadata clients next to the registered ones; reads always reach the database.</summary>
public interface IMetadataClientStore
{
    Task<StoredMetadataClient?> FindAsync(string clientId, CancellationToken cancellationToken = default);

    /// <summary>Replaces the stored client, or creates it when that is allowed; a concurrent save counts as this one.</summary>
    Task<MetadataClientSaveResult> SaveAsync(
        string clientId, StoredMetadataClient client, bool mayCreate, CancellationToken cancellationToken = default);

    /// <summary>Marks the stored client invalid until the next save, unless it was validated after the failed check began.</summary>
    Task InvalidateAsync(string clientId, DateTimeOffset checkedAt, CancellationToken cancellationToken = default);
}

/// <summary>A metadata client as last validated.</summary>
public sealed record StoredMetadataClient(ClientMetadataDocument Document, DateTimeOffset ValidatedAt, DateTimeOffset FreshUntil)
{
    /// <summary>True when a later check found the document invalid or gone, so this copy must not serve anymore.</summary>
    public bool IsInvalid { get; init; }
}

public enum MetadataClientSaveResult
{
    Saved,

    /// <summary>The client is not stored and must not be created.</summary>
    Missing,

    /// <summary>The store does not accept the client.</summary>
    Refused,
}
