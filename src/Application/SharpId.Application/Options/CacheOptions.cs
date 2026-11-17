using System.ComponentModel.DataAnnotations;

namespace SharpId.Application.Options;

public sealed class CacheOptions : IValidatableObject
{
    public const string SectionName = "Cache";

    [EnumDataType(typeof(CacheProvider))]
    public CacheProvider Provider { get; set; } = CacheProvider.Memory;

    /// <summary>Required for Redis.</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Prefixes every Redis key, so several deployments can share one Redis.</summary>
    [Required]
    public string InstanceName { get; set; } = "sharpid:";

    /// <summary>Also the longest time a replica on the Memory provider can serve a changed entry.</summary>
    [Range(typeof(TimeSpan), "00:00:10", "01:00:00")]
    public TimeSpan EntryLifetime { get; set; } = TimeSpan.FromMinutes(5);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Provider == CacheProvider.Redis && string.IsNullOrWhiteSpace(ConnectionString))
        {
            yield return new ValidationResult("ConnectionString is required for the Redis cache provider.", [nameof(ConnectionString)]);
        }
    }
}
