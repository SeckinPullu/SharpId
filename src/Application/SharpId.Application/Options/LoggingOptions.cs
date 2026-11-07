using System.ComponentModel.DataAnnotations;

namespace SharpId.Application.Options;

public sealed class LoggingOptions
{
    public const string SectionName = "Logging";

    [Range(1, 3650)]
    public int RetentionDays { get; set; } = 30;

    public DatabaseLoggingOptions Database { get; set; } = new();
}

public sealed class DatabaseLoggingOptions
{
    public bool Enabled { get; set; } = true;
}
