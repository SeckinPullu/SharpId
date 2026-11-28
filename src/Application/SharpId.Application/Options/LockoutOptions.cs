using System.ComponentModel.DataAnnotations;

namespace SharpId.Application.Options;

/// <summary>When wrong passwords lock a user, which no setting turns off.</summary>
public sealed class LockoutOptions
{
    public const string SectionName = "Lockout";

    [Range(3, 20)]
    public int MaxFailedAttempts { get; set; } = 5;

    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
    public TimeSpan Duration { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>A failure older than this, measured from the last one, no longer counts.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
    public TimeSpan FailureWindow { get; set; } = TimeSpan.FromHours(1);
}
