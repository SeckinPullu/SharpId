namespace SharpId.Domain.Entities;

/// <summary>The single record of which key the stored data is encrypted with, and how far re-encrypting it has come.</summary>
public sealed class SecretRotation
{
    /// <summary>The key of the only row.</summary>
    public const int SingletonId = 1;

    /// <summary>A 4-byte key id as lowercase hex.</summary>
    public const int KeyIdLength = 8;

    public const int MaxEntityTypeLength = 128;

    /// <summary>Room for 56 comma-separated key ids, far more secrets than anyone configures at once.</summary>
    public const int MaxCoveredKeyIdsLength = 512;

    private const char KeyIdSeparator = ',';

    private SecretRotation()
    {
    }

    private SecretRotation(string targetKeyId, DateTimeOffset now)
    {
        Id = SingletonId;
        TargetKeyId = targetKeyId;
        StartedAt = now;
        Version = Guid.NewGuid();
    }

    public int Id { get; private set; }

    /// <summary>The key id every stored value is, or is being, encrypted with.</summary>
    public string TargetKeyId { get; private set; } = string.Empty;

    /// <summary>The entity type being scanned, or null once the rotation completed.</summary>
    public string? EntityType { get; private set; }

    /// <summary>The key of the last re-encrypted record of <see cref="EntityType"/>, or null before its first batch.</summary>
    public Guid? LastId { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>The comma-separated key ids configured when the rotation completed; null while it runs.</summary>
    public string? CoveredKeyIds { get; private set; }

    /// <summary>Changes on every write, so a stale run saving over a newer one fails.</summary>
    public Guid Version { get; private set; }

    public bool IsCompleted => CompletedAt is not null;

    /// <summary>A rotation with nothing to re-encrypt, since all data uses the target key already.</summary>
    public static SecretRotation CreateCompleted(string targetKeyId, IEnumerable<string> configuredKeyIds, DateTimeOffset now)
    {
        var rotation = new SecretRotation(RequireKeyId(targetKeyId), now);
        rotation.CoveredKeyIds = JoinKeyIds(rotation.TargetKeyId, configuredKeyIds);
        rotation.CompletedAt = now;

        return rotation;
    }

    /// <summary>A rotation that re-encrypts every record with the target key, starting at <paramref name="firstEntityType"/>.</summary>
    public static SecretRotation Start(string targetKeyId, string firstEntityType, DateTimeOffset now)
    {
        var rotation = new SecretRotation(RequireKeyId(targetKeyId), now);
        rotation.EntityType = RequireEntityType(firstEntityType);

        return rotation;
    }

    /// <summary>Starts over for a new target key, completed or not, since records may use any configured key.</summary>
    public void Restart(string targetKeyId, string firstEntityType, DateTimeOffset now)
    {
        TargetKeyId = RequireKeyId(targetKeyId);
        EntityType = RequireEntityType(firstEntityType);
        LastId = null;
        StartedAt = now;
        CompletedAt = null;
        CoveredKeyIds = null;
        Version = Guid.NewGuid();
    }

    /// <summary>Moves the cursor past a re-encrypted batch of the current entity type.</summary>
    public void Advance(Guid lastId)
    {
        RequireRunning();
        LastId = lastId;
        Version = Guid.NewGuid();
    }

    /// <summary>Continues with the first record of another entity type.</summary>
    public void MoveTo(string entityType)
    {
        RequireRunning();
        EntityType = RequireEntityType(entityType);
        LastId = null;
        Version = Guid.NewGuid();
    }

    /// <summary>Records that every entity type was re-encrypted with the target key, and which key ids were configured then.</summary>
    public void Complete(IEnumerable<string> configuredKeyIds, DateTimeOffset now)
    {
        RequireRunning();
        var covered = JoinKeyIds(TargetKeyId, configuredKeyIds);
        EntityType = null;
        LastId = null;
        CompletedAt = now;
        CoveredKeyIds = covered;
        Version = Guid.NewGuid();
    }

    /// <summary>True when the rotation completed while the key was configured, so no record can carry it unrewritten.</summary>
    public bool Covers(string keyId)
    {
        ArgumentNullException.ThrowIfNull(keyId);

        // Completing always records the keys; without them only the target counts, which errs towards another scan.
        return IsCompleted
            && (keyId == TargetKeyId || (CoveredKeyIds?.Split(KeyIdSeparator).Contains(keyId, StringComparer.Ordinal) ?? false));
    }

    private void RequireRunning()
    {
        if (IsCompleted)
        {
            throw new InvalidOperationException("The secret rotation has already completed.");
        }
    }

    private static string RequireKeyId(string keyId)
    {
        ArgumentNullException.ThrowIfNull(keyId);

        if (keyId.Length != KeyIdLength || !keyId.All(char.IsAsciiHexDigitLower))
        {
            throw new ArgumentException($"A key id is {KeyIdLength} lowercase hex digits.", nameof(keyId));
        }

        return keyId;
    }

    private static string JoinKeyIds(string targetKeyId, IEnumerable<string> configuredKeyIds)
    {
        ArgumentNullException.ThrowIfNull(configuredKeyIds);

        var joined = string.Join(KeyIdSeparator, configuredKeyIds.Select(RequireKeyId).Prepend(targetKeyId).Distinct(StringComparer.Ordinal));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(joined.Length, MaxCoveredKeyIdsLength, nameof(configuredKeyIds));

        return joined;
    }

    private static string RequireEntityType(string entityType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityType);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(entityType.Length, MaxEntityTypeLength, nameof(entityType));

        return entityType;
    }
}
