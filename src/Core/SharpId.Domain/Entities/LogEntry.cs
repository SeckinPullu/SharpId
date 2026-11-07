namespace SharpId.Domain.Entities;

/// <summary>A log event stored by the database log sink.</summary>
public sealed class LogEntry
{
    public const int MaxLevelLength = 16;

    private LogEntry()
    {
    }

    public LogEntry(DateTimeOffset timestamp, string level, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(level);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(level.Length, MaxLevelLength);

        Timestamp = timestamp;
        Level = level;
        Message = message;
    }

    public long Id { get; private set; }

    public DateTimeOffset Timestamp { get; private set; }

    public string Level { get; private set; } = string.Empty;

    public string? Message { get; private set; }

    public string? MessageTemplate { get; private set; }

    public string? Exception { get; private set; }

    public string? Properties { get; private set; }
}
