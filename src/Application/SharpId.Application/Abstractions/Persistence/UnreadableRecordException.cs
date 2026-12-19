namespace SharpId.Application.Abstractions.Persistence;

/// <summary>Thrown when a stored record cannot be decrypted with any configured key; names the record, never its values.</summary>
public sealed class UnreadableRecordException : Exception
{
    public UnreadableRecordException()
    {
    }

    public UnreadableRecordException(string message)
        : base(message)
    {
    }

    public UnreadableRecordException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public UnreadableRecordException(string entityType, Guid? id, Guid? afterId, Exception innerException)
        : base(Describe(entityType, id, afterId), innerException)
    {
        EntityType = entityType;
        Id = id;
        AfterId = afterId;
    }

    public string? EntityType { get; }

    /// <summary>The unreadable record, or null when it could not be singled out.</summary>
    public Guid? Id { get; }

    /// <summary>The key the batch holding the record starts after, or null for the first batch.</summary>
    public Guid? AfterId { get; }

    private static string Describe(string entityType, Guid? id, Guid? afterId) => id is not null
        ? $"{entityType} {id} cannot be decrypted with the configured secrets."
        : $"A {entityType} record after {afterId?.ToString() ?? "the start"} cannot be decrypted with the configured secrets.";
}
