using SharpId.Application.Authorization;

namespace SharpId.Api.Models;

public sealed class ConsentViewModel
{
    public required string ClientName { get; init; }

    /// <summary>Set for a metadata client, whose name is only its own claim.</summary>
    public MetadataClientOrigin? Origin { get; init; }

    public required IReadOnlyList<ConsentScope> Scopes { get; init; }

    /// <summary>The authorization request, posted back with the user's answer.</summary>
    public required IReadOnlyList<KeyValuePair<string, string?>> Parameters { get; init; }
}
