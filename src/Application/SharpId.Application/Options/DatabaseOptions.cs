using System.ComponentModel.DataAnnotations;

namespace SharpId.Application.Options;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    [Required]
    [EnumDataType(typeof(DatabaseProvider))]
    public DatabaseProvider? Provider { get; set; }

    [Required]
    public string? ConnectionString { get; set; }

    public bool AutoMigrate { get; set; } = true;
}
