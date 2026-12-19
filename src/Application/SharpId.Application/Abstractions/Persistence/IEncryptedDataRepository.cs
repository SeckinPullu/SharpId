namespace SharpId.Application.Abstractions.Persistence;

/// <summary>Re-encrypts the stored personal data and keys of every entity type with the current key.</summary>
public interface IEncryptedDataRepository
{
    /// <summary>The entity types that hold encrypted values, in the fixed order rotation scans them.</summary>
    IReadOnlyList<string> EntityTypes { get; }

    /// <summary>Marks the next batch of records after <paramref name="afterId"/>, in key order, for re-encryption by the next save.</summary>
    /// <exception cref="UnreadableRecordException">A record in the batch cannot be decrypted with any configured key.</exception>
    Task<EncryptedBatch> ReencryptBatchAsync(string entityType, Guid? afterId, int batchSize, CancellationToken cancellationToken = default);
}

/// <summary>How many records a batch holds and the key of its last one, which is null for an empty batch.</summary>
public sealed record EncryptedBatch(int Count, Guid? LastId);
