using System.ComponentModel.DataAnnotations;

namespace SharpId.Application.Options;

public sealed class TokenOptions
{
    public const string SectionName = "Tokens";

    [Range(typeof(TimeSpan), "00:00:30", "00:10:00")]
    public TimeSpan AuthorizationCodeLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Also the id_token lifetime.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);
}
